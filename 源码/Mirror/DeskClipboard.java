// SPDX-License-Identifier: Apache-2.0
// Yun Link: explicit ADB desktop clipboard sharing. Uses scrcpy's shell context/wrappers.
// No listener on a network port, no initial copy, no plaintext in argv or logs.
package com.genymobile.scrcpy;

import android.content.*;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.net.Uri;
import android.os.*;
import com.genymobile.scrcpy.wrappers.ServiceManager;

import java.io.*;
import java.util.UUID;
import java.util.concurrent.*;

public final class DeskClipboard {
    private static final int TEXT=1, IMAGE=2, READY=3, SKIPPED=4, ACK=5, UNSUPPORTED=6;
    private static final int MAX_PNG=8388608, MAX_TEXT=262144;
    private static final String AUTHORITY="dev.androiddesk.client.parity.desktopclip";
    private static final DataOutputStream output=new DataOutputStream(new FileOutputStream(FileDescriptor.out));
    // The Windows ADB shell stdin may be in text mode (0x1a ends a stream).
    // Frame base64 using a fixed ASCII header so payload size and PNG bytes survive.
    private static final DataInputStream input=new DataInputStream(new BufferedInputStream(new FileInputStream(FileDescriptor.in)));
    private static final ExecutorService updates=Executors.newSingleThreadExecutor();
    private static final byte[] empty=new byte[0];
    private static ClipboardManager manager;
    private static long lastClipStamp=Long.MIN_VALUE;
    private static boolean own(ClipDescription d) {
        if (d==null) return true;
        PersistableBundle extras=d.getExtras();
        return extras!=null && (extras.getBoolean(DeskText.LOCAL,false)||extras.getBoolean(DeskText.SENSITIVE,false));
    }
    private static synchronized void send(int type,byte[] data) {
        try {
            byte[] payload=android.util.Base64.encode(data,android.util.Base64.NO_WRAP);
            output.writeBytes(String.format(java.util.Locale.ROOT,"%d%08X",type,payload.length));
            output.write(payload);output.flush();
        } catch (IOException closed) { System.exit(0); }
    }
    private static ContentResolver resolver() {
        return FakeContext.get().getContentResolver();
    }
    private static byte[] png(Uri uri)throws IOException {
        try(InputStream stream=resolver().openInputStream(uri); ByteArrayOutputStream bytes=new ByteArrayOutputStream()) {
            if(stream==null)throw new IOException();
            byte[] buf=new byte[32768];
            for(int n;(n=stream.read(buf))!=-1;){
                if(bytes.size()+n>MAX_PNG)throw new IOException();
                bytes.write(buf,0,n);
            }
            byte[] data=bytes.toByteArray();
            BitmapFactory.Options options=new BitmapFactory.Options();
            options.inJustDecodeBounds=true;
            BitmapFactory.decodeByteArray(data,0,data.length,options);
            if(options.outWidth<=0||options.outHeight<=0||(long)options.outWidth*options.outHeight>16777216)throw new IOException();
            if("image/png".equals(options.outMimeType))return data;
            Bitmap bitmap=BitmapFactory.decodeByteArray(data,0,data.length);
            if(bitmap==null)throw new IOException();
            bytes.reset();
            try{
                if(!bitmap.compress(Bitmap.CompressFormat.PNG,100,bytes)||bytes.size()>MAX_PNG)throw new IOException();
                return bytes.toByteArray();
            }finally{bitmap.recycle();}
        }
    }
    private static void copyOut() {
        try {
            if (own(manager.getPrimaryClipDescription()))return;
            ClipData clip=manager.getPrimaryClip();
            if(clip==null||clip.getItemCount()==0||own(clip.getDescription()))return;
            long stamp=clip.getDescription().getTimestamp();
            if(stamp>0&&stamp==lastClipStamp)return; // e.g. framework text classification
            lastClipStamp=stamp;
            ClipData.Item item=clip.getItemAt(0);
            Uri uri=item.getUri();
            if(uri!=null&&"content".equals(uri.getScheme())&&clip.getDescription().hasMimeType("image/*")){
                send(IMAGE,png(uri));
            }else if(item.getText()!=null){
                byte[] text=item.getText().toString().getBytes("UTF-8");
                if(text.length>0&&text.length<=MAX_TEXT)send(TEXT,text);else send(SKIPPED,empty);
            }
        } catch(Exception unsupported){send(SKIPPED,empty);}
    }
    private static void receive(int kind,byte[] data)throws IOException {
        ClipData clip;
        if(kind==TEXT)clip=ClipData.newPlainText("Yun Link",new String(data,"UTF-8"));
        else {
            BitmapFactory.Options check=new BitmapFactory.Options();
            check.inJustDecodeBounds=true;
            BitmapFactory.decodeByteArray(data,0,data.length,check);
            if(!"image/png".equals(check.outMimeType)||check.outWidth<1||check.outHeight<1
                    ||(long)check.outWidth*check.outHeight>16777216)throw new IOException();
            Uri uri=Uri.parse("content://"+AUTHORITY+"/"+UUID.randomUUID().toString().replace("-","")+".png");
            try(OutputStream stream=resolver().openOutputStream(uri,"w")){
                if(stream==null)throw new IOException();
                stream.write(data);
            }
            clip=new ClipData("Yun Link",new String[]{"image/png"},new ClipData.Item(uri));
        }
        DeskText.mark(clip,false);
        manager.setPrimaryClip(clip);
        send(ACK,new byte[]{(byte)kind});
    }
    public static void main(String[] args) {
        try {
            if(Build.VERSION.SDK_INT<28) return;
            CleanUp.unlinkSelf();
            Server.prepareMainLooper();
            Workarounds.apply();
            manager=ServiceManager.getClipboardManager().system();
            manager.addPrimaryClipChangedListener(()->updates.execute(DeskClipboard::copyOut));
            send(READY,empty);
            new Thread(()->{
                try{
                    while(true){
                        int kind=input.readUnsignedByte()-'0';
                        byte[] header=new byte[8];input.readFully(header);
                        int length=Integer.parseInt(new String(header,"US-ASCII"),16);
                        int limit=kind==TEXT?MAX_TEXT:MAX_PNG;
                        if((kind!=TEXT&&kind!=IMAGE)||length<=0||length>4*((limit+2)/3))return;
                        byte[] encoded=new byte[length];input.readFully(encoded);
                        byte[] payload=android.util.Base64.decode(encoded,android.util.Base64.NO_WRAP);
                        if(payload.length>limit)return;
                        try{receive(kind,payload);}catch(Exception|LinkageError ex){send(UNSUPPORTED,empty);}
                    }
                }catch(IOException|IllegalArgumentException disconnected){}finally{System.exit(0);}
            },"Yun Link clipboard").start();
            Looper.loop();
        }finally{System.exit(0);}
    }
}
