"""Negative and positive controls for the acceptance verifier. Never edit project evidence."""
import tempfile
import unittest
import zipfile
from pathlib import Path
from unittest.mock import patch

import acceptance as gate


class AcceptanceGuard(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        location = patch.object(gate, "D", self.root)
        location.start()
        self.addCleanup(location.stop)
        self.log = self.root / "test.log"
        self.log.write_bytes(b"test-only positive control")
        self.sha = gate.digest(self.log)
        self.record = dict(phase="device", build="b", entry="product", physical=True,
                           files={self.log.name: self.sha})
        self.item = dict(build="b", observations=[self.record])
        self.build = dict(kind="product", outputs={"sample.apk": "a"*64})

    def verify(self, phase="device", excluded=()):
        gate.check_pass_evidence("SAMPLE", self.item, {"b": self.build}, phase, excluded)

    def test_matching_phase_and_hash(self):
        self.verify()
        with self.assertRaises(ValueError):
            self.verify("runtime")
        self.log.write_bytes(b"edited")
        with self.assertRaises(ValueError):
            self.verify()

    def test_module_build_cannot_pass(self):
        self.build["outputs"]["AndroidDesk.HostCheck.exe"] = "b"*64
        with self.assertRaises(ValueError):
            self.verify()

    def test_renamed_archive_cannot_pass(self):
        with self.assertRaises(ValueError):
            self.verify(excluded={self.sha})

    def test_wrong_build_or_simulator_or_test_entry(self):
        for key, wrong in [("build", "other"), ("physical", False), ("entry", "fixture")]:
            with self.subTest(key=key), patch.dict(self.record, {key:wrong}):
                with self.assertRaises(ValueError):
                    self.verify()

    def test_virtual_drive_regression(self):
        # Exercise only temporary source copies. Never attach a drive or touch device data.
        src = self.root / "源码"
        src.mkdir()
        for name in ("Build.ps1", "Files.xaml", "Panel.xaml", "DeskAccess.cs",
                     "FileManagerWindow.cs", "NativeDrive.cs", "DriveChanges.cs"):
            (src/name).write_bytes((gate.ROOT/"源码"/name).read_bytes())
        self.assertEqual([], list(gate.mount_blockers(self.root)))
        for name, fragment, key in (
            ("Files.xaml", 'x:Name="Mount"', "EXISTING.MOUNT.01"),
            ("DeskAccess.cs", "view.MountPath", "EXISTING.FILE.14"),
            ("DriveChanges.cs", "Conflict.DriveWrite", "EXISTING.MOUNT.01"),
            ("NativeDrive.cs", "CfDisconnectSyncRoot(key)", "EXISTING.FILE.15"),
            ("Build.ps1", "NativeDrive.cs", "EXISTING.MOUNT.01"),
        ):
            with self.subTest(name=name):
                path = src/name
                original = path.read_bytes()
                path.write_bytes(original.replace(fragment.encode(), b""))
                self.assertTrue(any(m.startswith(key) for m in gate.mount_blockers(self.root)))
                path.write_bytes(original)

    def test_legacy_source_and_apk(self):
        android = self.root / "AndroidDesk-VPlus"
        android.mkdir()
        (android / "MainActivity.java").write_text('headers.put("X-Desk-Display", value)', encoding="utf8")
        win = self.root / "源码"
        win.mkdir()
        (win / "DeskAccess.cs").write_text("var h = new StreamHost(p)", encoding="utf8")
        apk = self.root / "test.apk"
        with zipfile.ZipFile(apk, "w") as output:
            output.writestr("classes2.dex", b"X-Desk-Display")
            output.writestr("assets/embedded.apk", b"placeholder")
        failures = list(gate.route_blockers(self.root, self.root, apk))
        self.assertEqual(4, len(failures))
        for name in ("DeskAccess.cs", "MainActivity.java", "classes2.dex", "embedded.apk"):
            self.assertTrue(any(name in line for line in failures))


if __name__ == "__main__":
    unittest.main()
