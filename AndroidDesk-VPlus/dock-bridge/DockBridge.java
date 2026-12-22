/*
 * SPDX-License-Identifier: Apache-2.0
 * Includes adaptations of Genymobile/scrcpy 5.0.1 (Apache 2.0), Copyright
 * Genymobile, Romain Vimont and contributors: wrappers/ActivityManager,
 * wrappers/ContentProvider, wrappers/InputManager and device/Device.
 * Yun Link: one Android Binder endpoint, started explicitly by the user over
 * ADB. No listening port, network relay, elevated APK or system service.
 */
package dev.yunlink.dock;

import android.app.ActivityManager;
import android.content.AttributionSource;
import android.content.Context;
import android.os.Binder;
import android.os.Bundle;
import android.os.IBinder;
import android.os.Looper;
import android.os.Process;
import android.os.SystemClock;
import android.util.Log;
import android.view.Display;
import android.view.InputDevice;
import android.view.InputEvent;
import android.view.KeyEvent;
import android.view.MotionEvent;

import java.io.BufferedReader;
import java.io.InputStreamReader;
import java.lang.reflect.Method;

public final class DockBridge extends IDockControl.Stub {
    private static final String PKG="dev.androiddesk.client.parity";
    private static final String AUTH=PKG+".window";
    private static final String TAG="YunDockControl";
    private final int uid;
    private final Object displays;
    private final Method info;
    private final Object input;
    private final Method inject, setDisplay;
    private volatile boolean stopped;
    private int padScreen, darkScreen;
    private DockHid gamepad;
    private DockCursor cursor;
    private void hideCursor(){
        if(cursor!=null){
            try {cursor.close();} catch(RuntimeException ignored){}
            cursor=null;
        }
    }
    private void moveCursor(int id,int x,int y) throws Exception {
        Object d=info.invoke(displays,id);
        if(d==null)return;
        int width=d.getClass().getField("logicalWidth").getInt(d);
        int height=d.getClass().getField("logicalHeight").getInt(d);
        if(x<0||y<0||x>=width||y>=height)return;
        if(cursor==null||cursor.display!=id){
            hideCursor();
            int stack=d.getClass().getField("layerStack").getInt(d);
            if(stack<=0)return;
            cursor=new DockCursor(id,stack);
        }
        cursor.move(x,y);
    }
    private java.lang.Process recovery;
    private final Context context;
    private final DockAppDisplays appWindows;
    @Override public synchronized int openDisplay(android.view.Surface surface,int w,int h,int dpi) {
        if(!authorized() || surface==null){if(surface!=null)surface.release();return -1;}
        long token=Binder.clearCallingIdentity();
        try {return appWindows.create(surface,w,h,dpi);}
        catch(Exception error){Log.w(TAG,"Window creation failed",error);return -1;}
        finally{Binder.restoreCallingIdentity(token);}
    }
    @Override public synchronized boolean resizeDisplay(int id,int w,int h,int dpi) {
        if(!authorized() || !appWindows.owns(id))return false;
        long token=Binder.clearCallingIdentity();
        try{return appWindows.resize(id,w,h,dpi);}
        catch(Exception error){Log.w(TAG,"Window resize failed",error);return false;}
        finally{Binder.restoreCallingIdentity(token);}
    }
    @Override public synchronized void closeDisplay(int id) {
        if(!authorized() || !appWindows.owns(id))return;
        long token=Binder.clearCallingIdentity();
        try{
            if(id==padScreen)dropPad();
            if(cursor!=null && cursor.display==id)hideCursor();
            appWindows.release(id);
        }finally{Binder.restoreCallingIdentity(token);}
    }

    private DockBridge(Context shell, int owner) throws Exception {
        context=shell;
        appWindows=new DockAppDisplays(shell);
        uid=owner;
        Class<?> dm=Class.forName("android.hardware.display.DisplayManagerGlobal");
        displays=dm.getMethod("getInstance").invoke(null);
        info=dm.getMethod("getDisplayInfo",int.class);
        // Android 14+ uses InputManagerGlobal from InputShellCommand.
        Class<?> im=Class.forName("android.hardware.input.InputManagerGlobal");
        input=im.getMethod("getInstance").invoke(null);
        inject=im.getMethod("injectInputEvent",InputEvent.class,int.class);
        setDisplay=InputEvent.class.getMethod("setDisplayId",int.class);
    }

    // scrcpy's getContentProviderExternal + call, narrowed to this existing
    // DUMP-protected provider, user 0 and shell attribution. Drop the provider
    // reference after registration. Neither side accepts a caller-supplied UID.
    private static Bundle provider(String method, Bundle extras) throws Exception {
        Object am=ActivityManager.class.getMethod("getService").invoke(null);
        Class<?> api=Class.forName("android.app.IActivityManager");
        Binder token=new Binder();
        Object holder=api.getMethod("getContentProviderExternal",String.class,int.class,IBinder.class,String.class)
                .invoke(am, AUTH,0,token,null);
        if(holder==null)throw new IllegalStateException("Dock provider unavailable");
        try {
            Object p=holder.getClass().getField("provider").get(holder);
            AttributionSource source=new AttributionSource.Builder(Process.myUid())
                    .setPackageName("com.android.shell").build();
            return (Bundle)Class.forName("android.content.IContentProvider").getMethod("call",
                    AttributionSource.class,String.class,String.class,String.class,Bundle.class)
                    .invoke(p,source,AUTH,method,null,extras);
        } finally {
            api.getMethod("removeContentProviderExternal",String.class,IBinder.class).invoke(am,AUTH,token);
        }
    }

    public static void main(String[] args) {
        try {
            if(Process.myUid()!=2000 || args.length!=1)throw new SecurityException();
            Looper.prepareMainLooper();
            if(!"start".equals(args[0])) {
                boolean stop="stop".equals(args[0]);
                Bundle status=provider(stop?"dock.stop":"dock.status",new Bundle());
                System.out.println(status!=null && status.getBoolean("ready")?"YUN_DOCK_READY":"YUN_DOCK_OFF");
                System.exit(0);
            }
            Class<?> at=Class.forName("android.app.ActivityThread");
            Object thread=at.getMethod("systemMain").invoke(null);
            Context shell=(Context)at.getMethod("getSystemContext").invoke(thread);
            int owner=shell.getPackageManager().getApplicationInfo(PKG,0).uid;
            if(owner<10000 || owner>=100000)throw new SecurityException();
            DockBridge server=new DockBridge(shell,owner);
            Bundle payload=new Bundle();
            payload.putBinder("control",server);
            Bundle reply=provider("dock.attach",payload);
            IBinder client=reply==null?null:reply.getBinder("client");
            if(client==null){System.out.println("YUN_DOCK_ALREADY_RUNNING");System.exit(0);}
            client.linkToDeath(server::shutdown,0);
            Log.i(TAG,"Authorized dock controller ready");
            Runtime.getRuntime().addShutdownHook(new Thread(server::shutdown));
            Thread watcher=new Thread(()->{
                while(!server.stopped) {
                    SystemClock.sleep(350);
                    server.checkDisplays();
                }
                System.exit(0);
            },"YunLinkDisplayWatch");
            watcher.start();
            Looper.loop();
        } catch(Throwable e) {
            Log.e(TAG,"Dock control unavailable",e);
            System.err.println("YUN_DOCK_ERROR "+e.getClass().getSimpleName());
            System.exit(1);
        }
    }

    private boolean valid(int id, boolean physical) throws Exception {
        if(id<=0)return false;
        Object d=info.invoke(displays,id);
        if(d==null)return false;
        Class<?> c=d.getClass();
        int flags=c.getField("flags").getInt(d);
        if((flags&Display.FLAG_PRESENTATION)==0 || (flags&Display.FLAG_PRIVATE)!=0 ||
            c.getField("state").getInt(d)!=Display.STATE_ON)return false;
        // Display.TYPE_EXTERNAL is 2. A virtual scrcpy screen must never qualify
        // as the remaining physical output in console mode.
        if(physical && c.getField("type").getInt(d)!=2)return false;
        return true;
    }
    private boolean authorized() {
        return !stopped && Binder.getCallingUid()==uid;
    }
    private synchronized void checkDisplays() {
        if(padScreen==0 && darkScreen==0 && cursor==null)return;
        try {
            boolean locked=context.getSystemService(android.app.KeyguardManager.class).isKeyguardLocked();
            boolean awake=context.getSystemService(android.os.PowerManager.class).isInteractive();
            if(cursor!=null && (locked||!awake||!valid(cursor.display,false)||
                    SystemClock.elapsedRealtime()-cursor.last>7000))hideCursor();
            if(darkScreen!=0 && (!valid(darkScreen,true)||locked||!awake))restore();
            if(padScreen!=0 && (!valid(padScreen,false)||locked||!awake))dropPad();
        } catch(Exception unavailable){restore();dropPad();hideCursor();}
    }

    private static boolean powerState(boolean off) throws Exception {
        java.lang.Process p=new ProcessBuilder("dumpsys","display").redirectErrorStream(true).start();
        boolean internal=false,external=false;
        try(BufferedReader r=new BufferedReader(new InputStreamReader(p.getInputStream()))) {
            String line;
            while((line=r.readLine())!=null) {
                if(!line.trim().startsWith("DisplayDeviceInfo{"))continue;
                if(line.contains("type INTERNAL") && line.contains(off?"committedState OFF":"committedState ON"))internal=true;
                if(line.contains("type EXTERNAL") && line.contains("committedState ON"))external=true;
            }
        }
        return p.waitFor()==0 && internal && (!off||external);
    }
    private static int power(String operation) throws Exception {
        return new ProcessBuilder("cmd","display",operation,"0").redirectErrorStream(true).start().waitFor();
    }
    private String console(int id) throws Exception {
        if(!valid(id,true))return "请先连接实体外屏，电脑无线窗口不能单独输出";
        if(darkScreen==id)return "OK";
        if(darkScreen!=0 || !powerState(false))return "内屏状态已改变，请先恢复内屏";
        // A child watching a pipe survives an unexpected exit of the Binder host.
        // EOF releases the override even when Android kills the controller.
        recovery=new ProcessBuilder("sh","-c","cat >/dev/null; cmd display power-reset 0").start();
        darkScreen=id;
        boolean success=false;
        try {
            if(power("power-off")!=0)return "系统拒绝关闭内屏";
            for(int i=0;i<4;i++) {
                SystemClock.sleep(180);
                if(!valid(id,true))break;
                if(powerState(true)){
                    success=true;
                    Log.i(TAG,"Internal committed OFF, physical display "+id+" ON");
                    return "OK";
                }
            }
            return "未确认内屏已关闭，已请求恢复";
        } finally {if(!success)restore();}
    }
    private void restore() {
        if(darkScreen==0)return;
        try {
            if(recovery!=null)recovery.getOutputStream().close();
        } catch(Exception ignored){}
        recovery=null;
        try {
            if(power("power-reset")!=0)throw new IllegalStateException();
            darkScreen=0;
            Log.i(TAG,"Internal power override released");
        } catch(Exception e) {Log.w(TAG,"Display reset failed, retrying");}
    }
    private void dropPad() {
        if(gamepad!=null)gamepad.close();
        gamepad=null;
        padScreen=0;
    }
    private synchronized void shutdown() {
        stopped=true;
        appWindows.close();
        hideCursor();
        dropPad();
        restore();
    }

    @Override public synchronized String command(int id,String action,int arg,float offset) {
        if(!authorized())return "未授权";
        final long identity=Binder.clearCallingIdentity();
        try {
            if("stop".equals(action)){shutdown();return "OK";}
            if("hide".equals(action)){if(cursor!=null && cursor.display==id)hideCursor();return "OK";}
            if("release".equals(action)){
                if(cursor!=null && cursor.display==id)hideCursor();
                if(padScreen==id)dropPad();
                if(darkScreen==id)restore();
                return "OK";
            }
            if("unplug".equals(action)){if(padScreen==id)dropPad();return "OK";}
            if("wake".equals(action)){if(darkScreen==id)restore();return darkScreen==0?"OK":"正在恢复内屏";}
            if(!valid(id,false))return "外屏已断开或休眠";
            switch(action) {
                case "cursor":moveCursor(id,arg,(int)offset);return "OK";
                case "console":hideCursor();return console(id);
                case "dark":return id==darkScreen?"ON":"OFF";
                case "layout":return DockTopology.read(id);
                case "apply":return DockTopology.apply(id,arg,offset);
                case "gamepad":
                    if(padScreen!=id){
                        dropPad();
                        gamepad=new DockHid(id);
                        padScreen=id;
                    }
                    return "OK";
                default:return "不支持的控制请求";
            }
        } catch(Exception e){
            Log.w(TAG,"Dock operation failed: "+action,e);
            if("gamepad".equals(action))return "系统未能将手柄绑定到所选外屏";
            if(e instanceof IllegalStateException && e.getMessage()!=null)return e.getMessage();
            return "系统不支持该操作，请检查外屏与权限";
        } finally {Binder.restoreCallingIdentity(identity);}
    }
    @Override public synchronized boolean pad(int id,int[] v) {
        if(!authorized() || gamepad==null || id!=padScreen || v==null || v.length!=7)return false;
        long identity=Binder.clearCallingIdentity();
        try {
            gamepad.report(v[0],v[1],v[2],v[3],v[4],v[5],v[6]);
            return true;
        } catch(Exception e){dropPad();Log.w(TAG,"Controller lost");return false;}
        finally {Binder.restoreCallingIdentity(identity);}
    }
    // ZUI transfers input focus back to display 0 when the tablet is touched.
    // Only focus the visible task on a display we created, never a physical
    // screen or another application's desktop. Give the focus transaction one
    // frame before DOWN. A failed dispatch must not cause a duplicate click.
    private void focusWindow(int id) {
        if(!appWindows.owns(id))return;
        try {
            Class<?> api=Class.forName("android.app.IActivityTaskManager");
            Object service=Class.forName("android.app.ActivityTaskManager").getMethod("getService").invoke(null);
            java.util.List<?> roots=(java.util.List<?>)api.getMethod("getAllRootTaskInfosOnDisplay",int.class).invoke(service,id);
            for(Object root:roots) {
                android.app.TaskInfo task=(android.app.TaskInfo)root;
                if(task.topActivity==null || task.taskId<0 || root.getClass().getField("displayId").getInt(root)!=id ||
                        !root.getClass().getField("visible").getBoolean(root))continue;
                api.getMethod("setFocusedTask",int.class).invoke(service,task.taskId);
                SystemClock.sleep(35);
                return;
            }
        } catch(ReflectiveOperationException | RuntimeException e) {
            if(!reportedFocus) {
                reportedFocus=true;
                Log.w(TAG,"Window focus request unavailable: "+e.getClass().getSimpleName());
            }
        }
    }
    private boolean reportedFocus;
    // scrcpy Device.injectEvent: never fall back to the default display.
    private boolean deliver(int id,InputEvent e,int mode) {
        if(!authorized() || e==null)return false;
        long identity=Binder.clearCallingIdentity();
        try {
            if(!valid(id,false))return false;
            if(e instanceof MotionEvent) {
                int action=((MotionEvent)e).getActionMasked();
                if(action==MotionEvent.ACTION_DOWN)focusWindow(id);
                if(action==MotionEvent.ACTION_DOWN || action==MotionEvent.ACTION_UP)mode=2;
            }
            setDisplay.invoke(e,id);
            return Boolean.TRUE.equals(inject.invoke(input,e,mode));
        } catch(Exception error){Log.w(TAG,"Input rejected",error);return false;}
        finally {Binder.restoreCallingIdentity(identity);}
    }
    @Override public boolean key(int id,KeyEvent e) {
        if(e==null || e.getSource()!=InputDevice.SOURCE_KEYBOARD)return false;
        switch(e.getKeyCode()){
            case KeyEvent.KEYCODE_POWER:case KeyEvent.KEYCODE_SLEEP:case KeyEvent.KEYCODE_WAKEUP:
            case KeyEvent.KEYCODE_HOME:case KeyEvent.KEYCODE_APP_SWITCH:return false;
        }
        return deliver(id,e,e.getKeyCode()==KeyEvent.KEYCODE_PASTE?2:0);
    }
    // scrcpy 5.0.1 Controller.injectTouch: A mouse button transition has
    // both a DOWN/UP phase and a BUTTON_PRESS/BUTTON_RELEASE phase.
    private int pressedButton,buttonDisplay;
    private boolean button(int id,MotionEvent source,int action,int which) {
        MotionEvent event=MotionEvent.obtain(source);
        try {
            event.setAction(action);
            MotionEvent.class.getMethod("setActionButton",int.class).invoke(event,which);
            return deliver(id,event,0);
        } catch(ReflectiveOperationException err) {
            Log.w(TAG,"Button transition not supported");
            return false;
        } finally {event.recycle();}
    }
    @Override public synchronized boolean touch(int id,MotionEvent e) {
        try {
            if(!authorized() || e==null || e.getPointerCount()<1 || e.getPointerCount()>2)return false;
            int action=e.getActionMasked();
            if(e.getSource()==InputDevice.SOURCE_TOUCHSCREEN)return deliver(id,e,0);
            if(e.getSource()!=InputDevice.SOURCE_MOUSE || e.getPointerCount()!=1)return false;
            if(action==MotionEvent.ACTION_SCROLL)return deliver(id,e,0);
            if(action==MotionEvent.ACTION_DOWN) {
                int which=(e.getButtonState()&MotionEvent.BUTTON_SECONDARY)!=0 ?
                        MotionEvent.BUTTON_SECONDARY : MotionEvent.BUTTON_PRIMARY;
                if(!deliver(id,e,0))return false;
                buttonDisplay=id;
                pressedButton=which;
                return button(id,e,MotionEvent.ACTION_BUTTON_PRESS,which);
            }
            if(id!=buttonDisplay || pressedButton==0)return false;
            if(action==MotionEvent.ACTION_UP || action==MotionEvent.ACTION_CANCEL) {
                if(action==MotionEvent.ACTION_UP)button(id,e,MotionEvent.ACTION_BUTTON_RELEASE,pressedButton);
                buttonDisplay=pressedButton=0;
            }
            return deliver(id,e,0);
        } finally {if(e!=null)e.recycle();}
    }
}
