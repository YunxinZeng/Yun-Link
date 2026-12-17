// AndroidDesk test-only Android shell harness. No installation or permissions changed.
import android.view.InputEvent;
import android.view.InputDevice;
import android.view.MotionEvent;
import android.os.SystemClock;

public class DeskTouchTest {
    private final Object input;
    private final java.lang.reflect.Method inject;
    private final long start=SystemClock.uptimeMillis();
    private final MotionEvent.PointerProperties[] props=new MotionEvent.PointerProperties[10];
    private final MotionEvent.PointerCoords[] xy=new MotionEvent.PointerCoords[10];
    DeskTouchTest() throws Exception {
        Class<?> manager=Class.forName("android.hardware.input.InputManagerGlobal");
        input=manager.getMethod("getInstance").invoke(null);
        inject=manager.getMethod("injectInputEvent",InputEvent.class,int.class);
        for(int i=0;i<10;i++){
            props[i]=new MotionEvent.PointerProperties();
            props[i].id=i;props[i].toolType=MotionEvent.TOOL_TYPE_FINGER;
            xy[i]=new MotionEvent.PointerCoords();
            xy[i].x=1200+i*17;xy[i].y=800+i*7;xy[i].size=.04f;xy[i].pressure=1f;
        }
    }
    void send(int count,int action) throws Exception {
        MotionEvent e=MotionEvent.obtain(start,SystemClock.uptimeMillis(),action,count,props,xy,0,0,1,1,0,0,InputDevice.SOURCE_TOUCHSCREEN,0);
        try{if(!Boolean.TRUE.equals(inject.invoke(input,e,2)))throw new IllegalStateException("injection rejected");}
        finally{e.recycle();}
    }
    void cross() throws Exception {
        xy[0].x=1060;xy[0].y=735;xy[1].x=1500;xy[1].y=845;
        int n=0;
        try{
            send(1,0);n=1;send(2,5|(1<<8));n=2;
            for(int i=0;i<=40;i++){xy[0].x=1060+11*i;xy[1].x=1500-11*i;send(2,2);SystemClock.sleep(12);}
            send(2,6);n=1;props[0].id=1;xy[0]=xy[1];
            for(int i=0;i<8;i++){xy[0].y+=5;send(1,2);SystemClock.sleep(12);}
            send(1,1);n=0;
        }finally{if(n!=0)send(n,3);}
    }
    public static void main(String[] args)throws Exception {
        DeskTouchTest t=new DeskTouchTest();
        if(args.length==1 && "cancel-nine".equals(args[0]))t.send(9,MotionEvent.ACTION_CANCEL);
        else if(args.length==1 && "cross".equals(args[0]))t.cross();
        else throw new IllegalArgumentException();
        System.out.println("sequence delivered to Android");
    }
}
