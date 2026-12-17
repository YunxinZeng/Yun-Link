"""Compile upstream V+ files in an offline test environment. Copy no application into the product."""
import sys,hashlib,json
from pathlib import Path
v, out=map(Path,sys.argv[1:3])
lock=json.loads((Path(__file__).resolve().parents[2]/'AndroidDesk-VPlus/sources.lock.json').read_bytes())
common="app/src/main/jni/moonlight-core/moonlight-common-c/src/"
http="app/src/main/java/com/limelight/nvstream/http/"
def read(path):
    data=(v/path).read_bytes()
    if hashlib.sha256(data).hexdigest()!=lock[path]: raise ValueError(path)
    return data.decode('utf8')
def select(path,*ranges):
    lines=read(path).splitlines(keepends=True)
    return ''.join(''.join(lines[a-1:b]) for a,b in ranges)
def write(path,text):
    (out/path).write_bytes(('// SPDX-License-Identifier: GPL-3.0-only\n// Test-only extraction, see tools/host/extract.py\n'+text).encode('utf8'))
for f in ('RtspParser.c','SdpGenerator.c','PyrowaveProtocol.c'):read(common+f)
write('Context.c','#include "Limelight-internal.h"\n'+
      select(common+'Connection.c',(9,49))+select(common+'ControlStream.c',(15,16),(93,94))+
      select(common+'EndpointRefresh.c',(16,16))+select(common+'PlatformSockets.c',(44,65))+
      select(common+'Misc.c',(114,120),(127,130))+select(common+'Platform.c',(579,611)))
for name in ('PairingManager.kt','LimelightCryptoProvider.kt','HostHttpResponseException.kt'):
    read(http+name)
for name in ('key','cert'):read('app/src/androidTest/assets/enrollment/test-only-server-'+name+'.pem')
nv=http+'NvHTTP.kt'
write('NvHTTP.kt','''package com.limelight.nvstream.http
import java.io.*
import java.security.cert.X509Certificate
import java.util.Stack
import org.xmlpull.v1.*

// Keep upstream version and XML handling. Replace the network boundary only for tests.
class NvHTTP(private val test: PairHarness) {
    var serverCert: X509Certificate? = null
    fun unpair() { serverCert=null }
    fun executePairingCommand(query: String, wait: Boolean) = test.dispatch(query)
    fun executePairingChallenge() = test.step(5)
'''+select(nv,(616,618),(913,925))+'''
    companion object {
'''+select(nv,(1386,1434),(1490,1526))+'''
    }
}
''')
write('LimeLog.kt','''package com.limelight
object LimeLog {
    fun info(text: String) { println(text) }
    fun warning(text: String) { println(text) }
}
''')

