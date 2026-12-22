// SPDX-License-Identifier: GPL-3.0-only
package dev.yunlink.dock;

import android.graphics.*;
import android.os.SystemClock;
import android.view.Surface;
import android.view.SurfaceControl;

/** One small, input-transparent compositor layer. A Presentation would evict
 * the app on ZUI. No window, display capture or focus change is involved. */
final class DockCursor implements AutoCloseable {
    private final SurfaceControl layer;
    private final Surface surface;
    private final SurfaceControl.Transaction transaction=new SurfaceControl.Transaction();
    final int display;
    long last;
    DockCursor(int id,int stack) throws Exception {
        display=id;
        layer=new SurfaceControl.Builder().setName("Yun Link Cursor").setBufferSize(40,40)
                .setFormat(PixelFormat.RGBA_8888).setOpaque(false).setHidden(true).build();
        surface=new Surface(layer);
        try {
            Canvas c=surface.lockCanvas(null);
            try {
                c.drawColor(Color.TRANSPARENT,PorterDuff.Mode.CLEAR);
                Path path=new Path();
                path.moveTo(2,2);path.lineTo(5,30);path.lineTo(13,23);path.lineTo(19,36);
                path.lineTo(25,33);path.lineTo(19,20);path.lineTo(31,19);path.close();
                Paint p=new Paint(Paint.ANTI_ALIAS_FLAG);
                p.setStrokeJoin(Paint.Join.ROUND);
                p.setStyle(Paint.Style.STROKE);p.setStrokeWidth(4);p.setColor(0xff06131c);
                c.drawPath(path,p);
                p.setStyle(Paint.Style.FILL);p.setColor(Color.WHITE);c.drawPath(path,p);
            } finally {surface.unlockCanvasAndPost(c);}
            SurfaceControl.Transaction.class.getMethod("setLayerStack",SurfaceControl.class,int.class)
                    .invoke(transaction,layer,stack);
            transaction.setLayer(layer,1000000);
        } catch(Exception e){close();throw e;}
    }
    void move(int x,int y) {
        last=SystemClock.elapsedRealtime();
        transaction.setPosition(layer,x-2,y-2).setVisibility(layer,true).apply();
    }
    @Override public void close(){
        try{transaction.setVisibility(layer,false).apply();}finally{
            transaction.close();surface.release();layer.release();
        }
    }
}
