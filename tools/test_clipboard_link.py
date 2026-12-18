from pathlib import Path
import xml.etree.ElementTree as ET,re
import base64,os,subprocess as s,sys,uuid,threading,queue,struct,hashlib,time,zlib,binascii
root=Path(sys.argv[1]).absolute()
adb=[str(root/"adb/adb.exe"),"-s","emulator-5576"]
def call(*a):return s.check_output([*adb,*a],timeout=15)
assert call("emu","avd","name").strip().startswith(b"Android17-Lab")
def tap(text):
 call("shell","uiautomator","dump","/data/local/tmp/linkdesk-check.xml")
 doc=ET.fromstring(call("shell","cat","/data/local/tmp/linkdesk-check.xml"))
 node=next(e for e in doc.iter("node") if e.get("package")=="dev.androiddesk.client.parity" and e.get("text")==text and e.get("clickable")=="true")
 x,y,a,b=map(int,re.findall(r'\d+',node.get("bounds")))
 call("shell","input","tap",str((x+a)//2),str((y+b)//2))
call("shell","am","start","-W","-S","-n","dev.androiddesk.client.parity/com.limelight.DeskHome")
tap("共享剪贴板")
time.sleep(.4)
assert b"dev.androiddesk.client.parity/com.limelight.DeskClipboard" in call("shell","dumpsys","window")
remote="/data/local/tmp/linkdesk-clip-"+uuid.uuid4().hex+".jar"
call("push",str(root/"Screen control miracast/linkdesk-server"),remote)
proc=s.Popen([*adb,'shell','-T','CLASSPATH='+remote,'app_process','/','com.genymobile.scrcpy.DeskClipboard'],stdin=s.PIPE,stdout=s.PIPE,stderr=s.PIPE)
q=queue.Queue()
def read():
 while True:
  h=proc.stdout.read(9)
  if len(h)!=9:break
  kind,n=int(h[:1]),int(h[1:],16)
  if n>11184812:q.put((-1,b''));break
  b=base64.b64decode(proc.stdout.read(n),validate=True);q.put((kind,b))
 q.put((-2,b''))
threading.Thread(target=read,daemon=True).start()
def recv(expected,timeout=8):
 k,data=q.get(timeout=timeout)
 print("received",k,"size",len(data),flush=True)
 if k!=expected:raise ValueError("unexpected type")
 return data
def send(k,b):
 import base64
 b=base64.b64encode(b)
 proc.stdin.write(("%d%08X"%(k,len(b))).encode("ascii")+b);proc.stdin.flush()
def chunk(kind,data):
 return struct.pack(">I",len(data))+kind+data+struct.pack(">I",binascii.crc32(kind+data))
def png():
 return b'\x89PNG\r\n\x1a\n'+chunk(b'IHDR',struct.pack(">IIBBBBB",256,128,8,2,0,0,0))+chunk(b'IDAT',zlib.compress(b''.join(b'\0'+bytes([x,50,255-x])*256 for x in range(128))))+chunk(b'IEND',b'')
sample="联屏 Hello_93 + 设备 🌏".encode()
try:
 recv(3)
 assert q.empty()
 send(1,sample);assert recv(5)==b'\1'
 time.sleep(.4);assert q.empty()
 tap("粘贴文字或查看图片")
 time.sleep(.4)
 tap("复制文字")
 assert recv(1)==sample
 print("PASS bidirectional UTF-8 / no echo")
 time.sleep(1.0)
 assert q.empty(),"duplicate Android update"
 print("png size",len(png()));send(2,png());assert recv(5)==b'\2'
 time.sleep(.5);assert q.empty()
 tap("粘贴文字或查看图片")
 time.sleep(.6)
 print("PASS PNG deposited",flush=True)
 tap("复制这张图片")
 assert recv(2)==png()
 print("PASS bidirectional PNG byte match",hashlib.sha256(png()).hexdigest(),flush=True)
 time.sleep(1)
 assert q.empty()
finally:
 proc.stdin.close()
 try:proc.wait(timeout=4)
 except:proc.kill()
 print("rc",proc.returncode,"stderr size",len(proc.stderr.read()))
 print("self clean",call("shell","sh","-c","'if test -f "+remote+"; then echo no; else echo yes;fi'").strip())
