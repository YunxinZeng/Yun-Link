// SPDX-License-Identifier: GPL-3.0-only
package dev.yunlink.dock;
import android.view.KeyEvent;
import android.view.Surface;
import android.view.MotionEvent;
interface IDockControl {
    String command(int displayId, String action, int arg, float offset);
    boolean key(int displayId, in KeyEvent event);
    boolean touch(int displayId, in MotionEvent event);
    boolean pad(int displayId, in int[] values);
    int openDisplay(in Surface surface, int width, int height, int dpi);
    boolean resizeDisplay(int id, int width, int height, int dpi);
    void closeDisplay(int id);
}
