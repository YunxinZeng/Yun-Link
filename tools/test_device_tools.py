"""Windows packaging regression tests. Fixtures contain no executable code or user data."""
import os
from pathlib import Path
import subprocess
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[1]
STAGE = ROOT / '源码' / 'StageDeviceTools.ps1'
BUILD = ROOT / '源码' / 'Build.ps1'
MEDIA = 'Screen control miracast'


@unittest.skipUnless(os.name == 'nt', 'Windows PowerShell required')
class DeviceToolsTest(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory(prefix='AndroidDesk stage ')
        self.addCleanup(temp.cleanup)
        root = Path(temp.name)
        self.source, self.output = root / 'tools master', root / 'new panel'
        self.output.mkdir()
        parts = {
            'adb': ['NOTICE.txt', 'source.properties', 'AdbWinApi.dll', 'AdbWinUsbApi.dll', 'adb.exe'],
            MEDIA: ['scrcpy.exe', 'scrcpy-server', 'scrcpy.png', 'disconnected.png',
                    'LICENSE.txt', 'libusb-1.0.dll', 'avcodec-62.dll', 'avformat-62.dll',
                    'avutil-60.dll', 'swresample-6.dll', 'SDL3.dll'],
        }
        self.names = {Path(d) / f for d, files in parts.items() for f in files}
        for name in self.names:
            target = self.source / name
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(str(name).encode())

    def invoke(self, script=STAGE, error=None):
        args = ['powershell.exe', '-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass',
                '-File', str(script), '-OutputDir', str(self.output)]
        env = os.environ.copy()
        # Windows PowerShell must load its own modules even when invoked by pwsh.
        env.pop('PSMODULEPATH', None)
        env.pop('ANDROIDDESK_DEVICE_TOOLS', None)
        if script == STAGE:
            args.extend(['-DeviceToolsRoot', str(self.source)])
        result = subprocess.run(args, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, env=env, timeout=30)
        if error:
            self.assertNotEqual(result.returncode, 0)
            self.assertIn(error.encode(), result.stdout)
        else:
            self.assertEqual(result.returncode, 0, result.stdout)

    def test_regular_build_cannot_silently_omit_tools(self):
        self.invoke(BUILD, 'DeviceToolsRoot')
        self.assertFalse(any(self.output.iterdir()))

    def test_allowlist_and_repeat(self):
        for name in ('adb/adbkey', 'wireless control/devices.tsv', MEDIA+'/settings.ini',
                     MEDIA+'/private.png', MEDIA+'/run.bat', 'extra.exe'):
            path = self.source / name
            path.parent.mkdir(exist_ok=True)
            path.write_bytes(b'private')
        self.invoke()
        self.assertEqual({p.relative_to(self.output) for p in self.output.rglob('*') if p.is_file()}, self.names)
        prefs = self.output / MEDIA / 'settings.ini'
        prefs.write_bytes(b'keep')
        self.invoke()
        self.assertEqual(prefs.read_bytes(), b'keep')
        for name in self.names:
            self.assertEqual((self.output / name).read_bytes(), (self.source / name).read_bytes())

    def test_partial_tool_set_rejected_before_copy(self):
        (self.source / 'adb/adb.exe').unlink()
        self.invoke(error='Missing device tool')
        self.assertFalse(any(self.output.iterdir()))

    def test_mixed_libraries_rejected(self):
        (self.source / MEDIA / 'avcodec-61.dll').write_bytes(b'older')
        self.invoke(error='ambiguous')
        self.assertFalse(any(self.output.iterdir()))

    def test_existing_different_binary_preserved(self):
        other = self.output / 'adb/adb.exe'
        other.parent.mkdir()
        other.write_bytes(b'existing')
        self.invoke(error='Another version')
        self.assertEqual(other.read_bytes(), b'existing')
        self.assertFalse((self.output / MEDIA).exists())


if __name__ == '__main__':
    unittest.main()
