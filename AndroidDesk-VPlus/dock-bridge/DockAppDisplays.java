/*
 * SPDX-License-Identifier: Apache-2.0
 * Copyright (C) 2018 Genymobile
 * Copyright (C) 2018-2026 Romain Vimont
 *
 * Adapted from Genymobile/scrcpy v5.0.1, server/src/main/java/com/genymobile/scrcpy:
 * video/NewDisplayCapture.startNew, triggerResize, wrappers/DisplayManager
 * .createNewVirtualDisplay and FakeContext. Yun Link passes a window's Surface
 * directly, retains its own handles, and keeps the normal keyguard policy.
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 *     http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 */
package dev.yunlink.dock;

import android.content.AttributionSource;
import android.content.Context;
import android.content.ContextWrapper;
import android.hardware.display.DisplayManager;
import android.hardware.display.VirtualDisplay;
import android.os.Build;
import android.os.Process;
import android.util.Log;
import android.util.SparseArray;
import android.view.Display;
import android.view.Surface;

import java.lang.reflect.Constructor;

/** Accessed only from the dock's authenticated shell Binder, after clearCallingIdentity. */
final class DockAppDisplays implements AutoCloseable {
    private static final String NAME = "Yun Link App Window";
    private static final int SUPPORTS_TOUCH = 1 << 6;
    private static final int DESTROY_CONTENT_ON_REMOVAL = 1 << 8;
    private static final int TRUSTED = 1 << 10;
    private static final int OWN_DISPLAY_GROUP = 1 << 11;
    private static final int TOUCH_FEEDBACK_DISABLED = 1 << 13;
    private static final int OWN_FOCUS = 1 << 14;
    private static final int DEVICE_DISPLAY_GROUP = 1 << 15;

    // app_process receives ActivityThread's system context, but the actual
    // Binder identity is the shell. Attribute display creation to that UID.
    private static final class ShellContext extends ContextWrapper {
        ShellContext(Context systemContext) { super(systemContext); }
        @Override public String getPackageName() { return "com.android.shell"; }
        @Override public String getOpPackageName() { return getPackageName(); }
        @Override public Context getApplicationContext() { return this; }
        @Override public AttributionSource getAttributionSource() {
            return new AttributionSource.Builder(Process.myUid()).setPackageName(getPackageName()).build();
        }
    }

    private static final class Window {
        final VirtualDisplay display;
        final Surface surface;
        Window(VirtualDisplay display, Surface surface) {
            this.display = display;
            this.surface = surface;
        }
    }

    private final SparseArray<Window> windows = new SparseArray<>();
    private final Context base;
    private boolean closed;

    DockAppDisplays(Context systemContext) { base = systemContext; }

    // No mirroring, system decorations or unlocked-on-keyguard flag. The
    // orientation follows the host's content area rather than rotating its
    // buffer under the TextureView. Keep input and dimensions in one space.
    private static int flags() {
        int flags = DisplayManager.VIRTUAL_DISPLAY_FLAG_PUBLIC
                | DisplayManager.VIRTUAL_DISPLAY_FLAG_PRESENTATION
                | DisplayManager.VIRTUAL_DISPLAY_FLAG_OWN_CONTENT_ONLY
                | SUPPORTS_TOUCH | DESTROY_CONTENT_ON_REMOVAL
                | TRUSTED | OWN_DISPLAY_GROUP | TOUCH_FEEDBACK_DISABLED;
        if (Build.VERSION.SDK_INT >= 34) flags |= OWN_FOCUS | DEVICE_DISPLAY_GROUP;
        return flags;
    }

    private static void checkSize(int width, int height, int dpi) {
        if (width <= 0 || height <= 0 || dpi <= 0 || (long) width * height > Integer.MAX_VALUE / 4) {
            throw new IllegalArgumentException("Invalid app display geometry");
        }
    }

    // Takes ownership of the Binder-delivered Surface reference even on error.
    synchronized int create(Surface ownedSurface, int width, int height, int dpi) throws Exception {
        if (ownedSurface == null) throw new IllegalArgumentException("Missing Surface");
        VirtualDisplay vd = null;
        boolean saved = false;
        try {
            if (closed || Process.myUid() != Process.SHELL_UID || Build.VERSION.SDK_INT < 33) {
                throw new IllegalStateException("App displays require an authorized Android 13+ shell");
            }
            checkSize(width, height, dpi);
            if (!ownedSurface.isValid()) throw new IllegalArgumentException("Invalid Surface");
            Constructor<DisplayManager> ctor = DisplayManager.class.getDeclaredConstructor(Context.class);
            ctor.setAccessible(true);
            DisplayManager dm = ctor.newInstance(new ShellContext(base));
            vd = dm.createVirtualDisplay(NAME, width, height, dpi, ownedSurface, flags());
            Display display = vd == null ? null : vd.getDisplay();
            if (display == null || !display.isValid() || display.getDisplayId() <= Display.DEFAULT_DISPLAY
                    || (display.getFlags() & (Display.FLAG_PRIVATE | Display.FLAG_PRESENTATION)) != Display.FLAG_PRESENTATION
                    || !(boolean) Display.class.getMethod("isTrusted").invoke(display)) {
                throw new IllegalStateException("System did not grant a trusted public app display");
            }
            int id = display.getDisplayId();
            windows.put(id, new Window(vd, ownedSurface));
            saved = true;
            return id;
        } finally {
            if (!saved) dispose(vd, ownedSurface);
        }
    }

    synchronized boolean owns(int id) {
        // Ownership outlives an abandoned SurfaceTexture. closeDisplay must
        // still be able to release its VirtualDisplay and Binder references.
        return windows.get(id) != null;
    }

    synchronized boolean resize(int id, int width, int height, int dpi) throws Exception {
        Window window = windows.get(id);
        if (window == null || !window.surface.isValid() || !window.display.getDisplay().isValid()) return false;
        checkSize(width, height, dpi);
        window.display.resize(width, height, dpi);
        return true;
    }

    private static void dispose(VirtualDisplay display, Surface surface) {
        try {
            if (display != null) display.release();
        } catch (RuntimeException e) {
            Log.w("YunDockControl", "App display release failed", e);
        } finally {
            surface.release();
        }
    }

    synchronized void release(int id) {
        Window window = windows.get(id);
        if (window == null) return;
        windows.remove(id);
        dispose(window.display, window.surface);
    }

    @Override public synchronized void close() {
        closed = true;
        while (windows.size() > 0) release(windows.keyAt(windows.size() - 1));
    }
}
