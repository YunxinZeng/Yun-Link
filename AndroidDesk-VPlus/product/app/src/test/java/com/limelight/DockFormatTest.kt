// SPDX-License-Identifier: GPL-3.0-only
package com.limelight

import org.junit.Assert.*
import org.junit.Test

class DockFormatTest {
    private val elf=ByteArray(64).apply {
        this[0]=127;this[1]=69;this[2]=76;this[3]=70
        this[4]=2;this[5]=1;this[16]=3;this[18]=183.toByte()
    }
    @Test fun supportsAarch64ExecutableAndPie(){
        assertEquals("binary",DockFormat.check(elf,64))
        elf[16]=2
        assertEquals("binary",DockFormat.check(elf,64))
    }
    @Test fun rejectsApkForeignElfAndTruncatedFiles(){
        for(header in listOf("PK\u0003\u0004".toByteArray(),elf.copyOf(40),elf.clone().apply {this[18]=62},elf.clone().apply {this[5]=2})){
            assertTrue(runCatching {DockFormat.check(header,header.size)}.isFailure)
        }
    }
    @Test fun requiresKnownShellInterpreter(){
        for(head in listOf("#!/bin/sh","#!/bin/ash","#!/usr/bin/env sh")) {
            assertEquals("script",DockFormat.check((head+"\necho OK").toByteArray(),32))
        }
        assertTrue(runCatching { DockFormat.check("#!/usr/bin/python".toByteArray(),18) }.isFailure)
    }
}
