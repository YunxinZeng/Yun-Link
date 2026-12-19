// SPDX-License-Identifier: GPL-3.0-only
package com.limelight

import java.util.Locale

/** Header checks decide execution. An extension alone must never turn arbitrary bytes into a program. */
internal enum class DockKind(val label:String) {
    ARM64("Linux · ARM64"), SHELL("Linux · sh"), FOREIGN_ELF("Linux · 其他架构"),
    WIN32("Windows · x86"), WIN64("Windows · x64"), WINARM("Windows · ARM64"),
    MSI("Windows · MSI"), IOS("iOS · iDroid"), MAC("macOS · iDroid"), DISK("x86 · RAW"),
    ISO("x86 · ISO"), ANDROID("Android APK"), DATA("文件"), INVALID("格式不匹配");

    val windows get()=this==WIN32 || this==WIN64 || this==WINARM || this==MSI
    val linux get()=this==ARM64 || this==SHELL

    companion object {
        fun classify(name:String,h:ByteArray):DockKind {
            val ext=name.substringAfterLast('.', "").lowercase(Locale.ROOT)
            fun oct(i:Int)=h[i].toInt() and 255
            fun short(i:Int)=oct(i) or (oct(i+1) shl 8)
            fun isBytes(vararg bytes:Int)=h.size>=bytes.size && bytes.indices.all { oct(it)==bytes[it] }
            val archive=isBytes(80,75,3,4)
            if(isBytes(127,69,76,70)) {
                if(h.size<52 || oct(5)!=1 || short(16) !in 2..3) return INVALID
                return when {
                    oct(4)==2 && short(18)==183 && h.size>=64 -> ARM64
                    else -> FOREIGN_ELF
                }
            }
            if(isBytes(35,33)) {
                val firstLine=String(h,0,minOf(h.size,256),Charsets.US_ASCII).substringBefore('\n').trimEnd()
                return if(firstLine in listOf("#!/bin/sh","#!/bin/ash","#!/usr/bin/env sh")) SHELL else INVALID
            }
            if(isBytes(77,90)) {
                if(h.size<64)return INVALID
                val at=short(60) or (short(62) shl 16)
                if(at<64 || at>h.size-24 || short(at)!=0x4550 || short(at+2)!=0 ||
                    short(at+22) and 2==0 || short(at+22) and 0x2000!=0) return INVALID
                return when(short(at+4)) { 0x14c->WIN32;0x8664->WIN64;0xaa64->WINARM;else->INVALID }
            }
            if (ext=="msi") return if(isBytes(208,207,17,224,161,177,26,225)) MSI else INVALID
            if (ext=="ipa" || ext=="tipa")return if(archive)IOS else INVALID
            if (ext=="apk") return if(archive) ANDROID else INVALID
            if (ext=="iso") return if (h.size>0x8006 &&
                String(h,0x8001,5,Charsets.US_ASCII)=="CD001") ISO else INVALID
            if(ext=="img" || ext=="raw") return if(h.size>=512 && short(510)==0xaa55) DISK else INVALID
            if (ext in setOf("dmg","app","pkg","mpkg") || isBytes(207,250,237,254) ||
                isBytes(206,250,237,254) || isBytes(254,237,250,207) ||
                isBytes(254,237,250,206) || isBytes(190,186,254,202) || isBytes(191,186,254,202) ||
                (ext!="class" && (isBytes(202,254,186,190) || isBytes(202,254,186,191))))return MAC
            return if(ext in setOf("exe","sh","elf","dll","sys")) INVALID else DATA
        }
    }
}

