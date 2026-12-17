// SPDX-License-Identifier: GPL-3.0-only
// Isolated JVM integration test only. No Android code, credentials or device data changed.
package com.limelight.nvstream.http

import com.sun.jna.Library
import com.sun.jna.Native
import com.sun.jna.Pointer
import java.io.File
import java.security.KeyFactory
import java.security.cert.CertificateFactory
import java.security.cert.X509Certificate
import java.security.spec.PKCS8EncodedKeySpec
import java.util.Base64

interface HostLibrary: Library {
    fun DeskTestPersistV1(attempt: Pointer, folder: ByteArray): Int
    fun DeskTestLookupV1(folder: ByteArray, pem: String, revoke: Int): Int
    fun DeskTestPairOpenV1(): Pointer?
    fun DeskTestPairCloseV1(attempt: Pointer)
    fun DeskTestPairVerifiedV1(attempt: Pointer): Int
    fun DeskTestPairStepV1(attempt: Pointer, step: Int, value: String, salt: String, pin: String, out: ByteArray, capacity: Int): Int
}

// Use the public enrollment fixture from V+'s androidTest tree, never a real key.
class Fixture(private val folder: File): LimelightCryptoProvider {
    override fun getClientCertificate() = CertificateFactory.getInstance("X.509")
        .generateCertificate(getPemEncodedClientCertificate().inputStream()) as X509Certificate
    override fun getPemEncodedClientCertificate() = File(folder,"test-only-server-cert.pem").readBytes()
    override fun getClientPrivateKey() = KeyFactory.getInstance("RSA").generatePrivate(
        PKCS8EncodedKeySpec(Base64.getDecoder().decode(File(folder,"test-only-server-key.pem")
            .readLines().filterNot { it.startsWith("-----") }.joinToString(""))))
    override fun encodeBase64String(data: ByteArray) = Base64.getEncoder().encodeToString(data)
}

class PairHarness(private val lib: HostLibrary, private val corrupt: Boolean=false): AutoCloseable {
    private val attempt=checkNotNull(lib.DeskTestPairOpenV1())
    override fun close() { lib.DeskTestPairCloseV1(attempt) }
    fun persist(folder: ByteArray) = lib.DeskTestPersistV1(attempt,folder)
    fun verified()=lib.DeskTestPairVerifiedV1(attempt)==1
    val calls=mutableListOf<Int>()
    fun step(index: Int, value: String="", salt: String=""): String {
        val out=ByteArray(32768)
        val n=lib.DeskTestPairStepV1(attempt,index,value,salt,"1974",out,out.size)
        check(n>0) { "ABI rejected step $index, rc=$n" }
        calls.add(index)
        return String(out,0,n,Charsets.UTF_8)
    }
    fun dispatch(query: String): String {
        val args=query.split('&').associate { it.substringBefore('=') to it.substringAfter('=') }
        return when {
            args["phrase"]=="getservercert" -> step(1,args.getValue("clientcert"),args.getValue("salt"))
            "clientchallenge" in args -> step(2,args.getValue("clientchallenge"))
            "serverchallengeresp" in args -> step(3,args.getValue("serverchallengeresp"))
            "clientpairingsecret" in args -> {
                val text=args.getValue("clientpairingsecret")
                step(4,if(corrupt) text.dropLast(1)+(if(text.last()=='0') '1' else '0') else text)
            }
            else -> error("Unexpected V+ call")
        }
    }
}

fun main(args: Array<String>) {
    val lib=Native.load(File(args[0]).absolutePath,HostLibrary::class.java)
    val client=Fixture(File(args[1]))
    val folder=(args[2]+"\u0000").toByteArray(Charsets.UTF_16LE)
    val pem=String(client.getPemEncodedClientCertificate(),Charsets.US_ASCII)
    println("Offline JVM pid="+ProcessHandle.current().pid())
    if(args[3]=="reload") {
        check(lib.DeskTestLookupV1(folder,pem,0)==1)
        check(lib.DeskTestLookupV1(folder,pem,1)==1)
        println("PASS restart loads paired certificate and revocation expires live authorization")
        return
    }
    if(args[3]=="revoked") {
        check(lib.DeskTestLookupV1(folder,pem,0)==0)
        println("PASS restarted process rejects disabled certificate")
        return
    }
    check(lib.DeskTestLookupV1(folder,pem,0)==0)
    val server="""<root status_code="200"><appversion>7.1.431.-1</appversion></root>"""
    for(test in listOf("valid","wrong-pin","bad-signature")) {
        PairHarness(lib,test=="bad-signature").use { transport ->
            val manager=PairingManager(NvHTTP(transport),client)
            val result=manager.pair(server,if(test=="wrong-pin") "0946" else "1974")
            val expected=when(test) {
                "valid" -> PairingManager.PairState.PAIRED
                "wrong-pin" -> PairingManager.PairState.PIN_WRONG
                else -> PairingManager.PairState.FAILED
            }
            check(result.state==expected && transport.verified()==(test=="valid")) { "Wrong state $test ${result.state}" }
            check(transport.calls==(1..when(test){"valid"->5; "wrong-pin"->3; else->4}).toList())
            check(transport.persist(folder)==if(test=="valid") 1 else 0)
            println("PASS $test state=${result.state} hostVerified=${transport.verified()} calls=${transport.calls}")
        }
    }
    PairHarness(lib).use { transport ->
        val reply=transport.step(2,"00".repeat(16))
        check("status_code=\"400\"" in reply && !transport.verified())
        check(runCatching {transport.step(5)}.isFailure)
        println("PASS out-of-order rejected, challenge not authorized")
    }
    println("Offline JNA only. Public test certificate. No HTTPS or device enrollment.")
}
