// SPDX-License-Identifier: GPL-3.0-only
package com.limelight

import org.junit.Assert.*
import org.junit.Test
import java.io.File

class DockInstallerTest {
    @Test fun onlyStandardPinnedAssetIsSelected() {
        assertEquals(
            "https://github.com/Droid-Deck/DroidDeck/releases/download/0.8.0085/DroidDeck-0.8.0085.apk",
            DockRelease.URL
        )
        assertEquals("com.droiddeck.launcher", DockInstaller.PACKAGE)
        assertEquals("00ff8001", DockRelease.hex(byteArrayOf(0, -1, -128, 1)))
    }

    @Test fun restrictsRedirectsToGitHubHttps() {
        assertTrue(DockRelease.allowed("github.com", true, 443))
        assertTrue(DockRelease.allowed("release-assets.githubusercontent.com", true, 443))
        assertFalse(DockRelease.allowed("github.com", false, 443))
        assertFalse(DockRelease.allowed("github.com", true, 8443))
        assertFalse(DockRelease.allowed("github.com.invalid", true, 443))
        assertFalse(DockRelease.allowed("example.githubusercontent.com", true, 443))
    }

    @Test fun requires64BitArmAndSupportedAndroid() {
        assertTrue(DockRelease.eligible(37, arrayOf("arm64-v8a", "armeabi-v7a")))
        assertFalse(DockRelease.eligible(37, arrayOf("armeabi-v7a")))
        assertFalse(DockRelease.eligible(25, arrayOf("arm64-v8a")))
    }

    @Test fun rejectsUnexpectedVariantVersionOrSigner() {
        val pkg = DockInstaller.PACKAGE
        val cert = DockRelease.SIGNER
        assertTrue(DockRelease.verifiedIdentity(pkg, 22, cert, 37))
        assertFalse(DockRelease.verifiedIdentity(pkg + ".other", 22, cert, 37))
        assertFalse(DockRelease.verifiedIdentity(pkg, 21, cert, 37))
        assertFalse(DockRelease.verifiedIdentity(pkg, 22, null, 37))
        assertFalse(DockRelease.verifiedIdentity(pkg, 22, DockRelease.V2, 37))
        assertTrue(DockRelease.verifiedIdentity(pkg, 22, DockRelease.V2, 26))
    }

    @Test fun rejectsIncompleteCache() {
        val tmp = File.createTempFile("droiddeck", ".apk")
        try {
            tmp.writeText("not an apk")
            assertFalse(DockRelease.matches(tmp))
        } finally {
            tmp.delete()
        }
    }
}
