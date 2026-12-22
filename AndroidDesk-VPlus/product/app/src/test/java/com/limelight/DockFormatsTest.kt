// SPDX-License-Identifier: GPL-3.0-only
package com.limelight
import org.junit.Assert.assertEquals
import org.junit.Test

class DockFormatsTest {
    private fun classify(name:String,b:ByteArray)=DockKind.classify(name,b)
    @Test fun shellAndSpoof() {
        assertEquals(DockKind.SHELL,classify("run","#!/bin/sh\necho ok".toByteArray()))
        assertEquals(DockKind.INVALID,classify("run.exe","echo ok".toByteArray()))
        assertEquals(DockKind.INVALID,classify("run.sh","#!/bin/shadow\n".toByteArray()))
    }
    @Test fun peArchitecturesAndInvalidOffsets() {
        val h=ByteArray(256)
        h[0]=77;h[1]=90;h[60]=64;h[64]=80;h[65]=69;h[86]=2
        for ((machine,expected) in listOf(0x8664 to DockKind.WIN64,0xaa64 to DockKind.WINARM,0x14c to DockKind.WIN32)) {
            h[68]=machine.toByte();h[69]=(machine shr 8).toByte()
            assertEquals(expected,classify("file.dat",h))
        }
        h[87]=0x20
        assertEquals(DockKind.INVALID,classify("lib.dll",h))
        h[87]=0;h[63]=127
        assertEquals(DockKind.INVALID,classify("file.exe",h))
    }
    @Test fun distinguishLinuxMachines() {
        val h=ByteArray(64)
        byteArrayOf(127,69,76,70,2,1).copyInto(h);h[16]=2;h[18]=183.toByte()
        assertEquals(DockKind.ARM64,classify("file",h))
        h[18]=62
        assertEquals(DockKind.FOREIGN_ELF,classify("file",h))
    }
    @Test fun appleAndMedia() {
        assertEquals(DockKind.MAC,classify("Some.app",byteArrayOf()))
        assertEquals(DockKind.MAC,classify("bin",byteArrayOf(-49,-6,-19,-2)))
        assertEquals(DockKind.MAC,classify("MachUniversal",byteArrayOf(-54,-2,-70,-65)))
        assertEquals(DockKind.DATA,classify("Java.class",byteArrayOf(-54,-2,-70,-66)))
        assertEquals(DockKind.IOS,classify("test.TIPA",byteArrayOf(80,75,3,4)))
        assertEquals(DockKind.INVALID,classify("bad.ipa",byteArrayOf(0)))
        assertEquals(DockKind.DISK,classify("boot.raw",ByteArray(512).apply{this[510]=85;this[511]=-86}))
        assertEquals(DockKind.ISO,classify("os.ISO",ByteArray(0x8100).apply{"CD001".toByteArray().copyInto(this,0x8001)}))
        assertEquals(DockKind.INVALID,classify("sample.msi",byteArrayOf()))
    }
    @Test fun shortFilesDoNotCrash(){
        for(i in 0..120)for(ext in listOf("exe","msi","app","iso","raw","ipa","apk","sh"))
            classify("a.$ext",ByteArray(i){0x4d})
    }
}

