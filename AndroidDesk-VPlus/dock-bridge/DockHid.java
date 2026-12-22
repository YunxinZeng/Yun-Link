/*
 * SPDX-License-Identifier: Apache-2.0
 * Copyright (C) 2018 Genymobile
 * Copyright (C) 2018-2026 Romain Vimont
 *
 * Adapted for Yun Link from Genymobile/scrcpy v5.0.1:
 * app/src/hid/hid_gamepad.c, app/src/uhid/gamepad_uhid.c,
 * server/src/main/java/com/genymobile/scrcpy/control/UhidManager.java
 * and wrappers/{ServiceManager,DisplayManager,InputManager}.java.
 * Changes: one short-lived device, V+ -> scrcpy report adapter, verify
 * the display association before delivering input, no output/rumble report.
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

import android.os.Build;
import android.os.IBinder;
import android.os.Process;
import android.os.SystemClock;
import android.system.Os;
import android.system.OsConstants;
import android.util.Log;
import android.view.Display;
import android.view.InputDevice;

import java.io.Closeable;
import java.io.FileDescriptor;
import java.io.IOException;
import java.lang.reflect.Method;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.nio.charset.StandardCharsets;

/** Owned by the authorized shell connection. Closing the fd unregisters the controller. */
final class DockHid implements Closeable {
    private static final String TAG = "YunDockHid";
    private static final String NAME = "Yun Link Xbox Pad";
    private static final int VENDOR = 0x045e, PRODUCT = 0x028e;
    private static final int UHID_CREATE2 = 11, UHID_INPUT2 = 12, REPORT_SIZE = 15;
    private static final short BUS_VIRTUAL = 0x06;
    // SC_HID_GAMEPAD_REPORT_DESC, unmodified. Android's product-specific key
    // layout maps the six axes to X, Y, Z, RZ, LTRIGGER and RTRIGGER.
    private static final byte[] DESCRIPTOR = {
        0x05, 0x01, 0x09, 0x05, (byte) 0xa1, 0x01, (byte) 0xa1, 0x00, 0x05, 0x01, 0x09, 0x30, 0x09, 0x31,
        0x09, 0x33, 0x09, 0x34, 0x15, 0x00, 0x27, (byte) 0xff, (byte) 0xff, 0x00, 0x00, 0x75, 0x10, (byte) 0x95,
        0x04, (byte) 0x81, 0x02, 0x05, 0x01, 0x09, 0x32, 0x09, 0x35, 0x15, 0x00, 0x26, (byte) 0xff, 0x7f,
        0x75, 0x10, (byte) 0x95, 0x02, (byte) 0x81, 0x02, 0x05, 0x09, 0x19, 0x01, 0x29, 0x10, 0x15, 0x00,
        0x25, 0x01, (byte) 0x95, 0x10, 0x75, 0x01, (byte) 0x81, 0x02, 0x05, 0x01, 0x09, 0x39, 0x15, 0x01,
        0x25, 0x08, 0x75, 0x04, (byte) 0x95, 0x01, (byte) 0x81, 0x42, (byte) 0xc0, (byte) 0xc0,
    };

    private final int displayId;
    private final String port = "yunlink:gamepad:" + Os.getpid() + ":" + SystemClock.uptimeMillis();
    private final Object manager;
    private final Method removePort, getDevice, associatedDisplay;
    private final ByteBuffer event = ByteBuffer.allocate(6 + REPORT_SIZE).order(ByteOrder.nativeOrder());
    private FileDescriptor fd;
    private boolean bound;
    private int deviceId = -1;
    private long checked;

    DockHid(int displayId) throws Exception {
        if (Process.myUid() != 2000 || displayId <= 0 || Build.VERSION.SDK_INT < 35) {
            throw new IOException("Gamepad requires authorized ADB, Android 15+ and a separate display");
        }
        this.displayId = displayId;
        String uniqueId = displayUniqueId(displayId);
        Class<?> api = Class.forName("android.hardware.input.IInputManager");
        Object service = Class.forName("android.os.ServiceManager").getMethod("getService", String.class)
                .invoke(null, "input");
        manager = Class.forName(api.getName() + "$Stub").getMethod("asInterface", IBinder.class)
                .invoke(null, service);
        Method addPort = api.getMethod("addUniqueIdAssociationByPort", String.class, String.class);
        removePort = api.getMethod("removeUniqueIdAssociationByPort", String.class);
        getDevice = api.getMethod("getInputDevice", int.class);
        associatedDisplay = InputDevice.class.getMethod("getAssociatedDisplayId");
        Method ids = api.getMethod("getInputDeviceIds");
        int[] before = (int[]) ids.invoke(manager);
        boolean ready = false;
        try {
            fd = Os.open("/dev/uhid", OsConstants.O_RDWR | OsConstants.O_CLOEXEC, 0);
            // Associate before creating the device, so even enumeration never targets
            // a different display. Do not route by descriptor shared by other pads.
            addPort.invoke(manager, port, uniqueId);
            bound = true;
            write(buildUhidCreate2Req(port));
            long until = SystemClock.uptimeMillis() + 2200;
            int lastDisplay = -1;
            do {
                Thread.sleep(25);
                outer: for (int id : (int[]) ids.invoke(manager)) {
                    for (int old : before) if (old == id) continue outer;
                    InputDevice gamepad = (InputDevice) getDevice.invoke(manager, id);
                    if (!isOurGamepad(gamepad)) continue;
                    lastDisplay = (int) associatedDisplay.invoke(gamepad);
                    if (lastDisplay != displayId) continue;
                    deviceId = id;
                    report(0, 0, 0, 0, 0, 0, 0);
                    ready = true;
                    Log.i(TAG, "UHID gamepad " + id + " on display " + displayId);
                    return;
                }
            } while (SystemClock.uptimeMillis() < until);
            throw new IOException("Gamepad not associated with target display, reported " + lastDisplay);
        } finally {
            if (!ready) close();
        }
    }

    private static String displayUniqueId(int id) throws Exception {
        Class<?> global = Class.forName("android.hardware.display.DisplayManagerGlobal");
        Object manager = global.getMethod("getInstance").invoke(null);
        Object info = global.getMethod("getDisplayInfo", int.class).invoke(manager, id);
        if (info == null) throw new IOException("Display disconnected");
        Class<?> type = info.getClass();
        int flags = type.getField("flags").getInt(info);
        String unique = (String) type.getField("uniqueId").get(info);
        if (unique == null || unique.isEmpty() || (flags & Display.FLAG_PRIVATE) != 0
                || (flags & Display.FLAG_PRESENTATION) == 0) {
            throw new IOException("Gamepad needs a public presentation display");
        }
        return unique;
    }

    private static boolean isOurGamepad(InputDevice device) {
        return device != null && NAME.equals(device.getName()) && device.isEnabled()
                && device.getVendorId() == VENDOR && device.getProductId() == PRODUCT
                && device.supportsSource(InputDevice.SOURCE_GAMEPAD)
                && device.supportsSource(InputDevice.SOURCE_JOYSTICK);
    }

    private static byte[] buildUhidCreate2Req(String phys) {
        ByteBuffer buf = ByteBuffer.allocate(280 + DESCRIPTOR.length).order(ByteOrder.nativeOrder());
        buf.putInt(UHID_CREATE2);
        buf.put(NAME.getBytes(StandardCharsets.US_ASCII));
        buf.position(4 + 128);
        buf.put(phys.getBytes(StandardCharsets.US_ASCII));
        buf.position(4 + 256);
        buf.putShort((short) DESCRIPTOR.length);
        buf.putShort(BUS_VIRTUAL);
        buf.putInt(VENDOR);
        buf.putInt(PRODUCT);
        buf.putInt(0); // version
        buf.putInt(0); // country
        buf.put(DESCRIPTOR);
        return buf.array();
    }

    private void write(byte[] data) throws Exception {
        if (Os.write(fd, data, 0, data.length) != data.length) throw new IOException("Short UHID write");
    }

    // ControllerPacket -> sc_hid_gamepad_get_button_id, by V+ flag bit.
    private static int buttons(int mask) {
        return ((mask & 0x3000) >> 12) // A / B
             | ((mask & 0xc000) >> 11) // X / Y
             | ((mask & 0x0300) >> 2)  // LB / RB
             | ((mask & 0x0020) << 5)  // View
             | ((mask & 0x0010) << 7)  // Menu
             | ((mask & 0x0400) << 2)  // Guide
             | ((mask & 0x00c0) << 7); // L3 / R3
    }

    // sc_hid_gamepad_get_dpad_value, indexed by V+ U/D/L/R low nibble.
    private static final byte[] HAT = {0, 1, 5, 1, 7, 8, 6, 8, 3, 2, 4, 2, 7, 8, 6, 8};

    private static short axis(int v) {
        return (short) (Math.max(-32767, Math.min(32767, v)) + 0x8000);
    }

    private static short trigger(int v) {
        return (short) (Math.max(0, Math.min(255, v)) * 32767 / 255);
    }

    // sc_hid_gamepad_event_from_slot plus UhidManager.buildUhidInput2Req.
    // V+ uses positive up while Android uses positive down.
    static byte[] encode(ByteBuffer buf, int flags, int lt, int rt, int lx, int ly, int rx, int ry) {
        buf.clear();
        buf.order(ByteOrder.nativeOrder());
        buf.putInt(UHID_INPUT2);
        buf.putShort((short) REPORT_SIZE);
        buf.order(ByteOrder.LITTLE_ENDIAN);
        buf.putShort(axis(lx));
        buf.putShort(axis(-ly));
        buf.putShort(axis(rx));
        buf.putShort(axis(-ry));
        buf.putShort(trigger(lt));
        buf.putShort(trigger(rt));
        buf.putShort((short) buttons(flags));
        buf.put(HAT[flags & 15]);
        return buf.array();
    }

    synchronized void report(int flags, int lt, int rt, int lx, int ly, int rx, int ry) throws Exception {
        if (fd == null || !bound || deviceId < 0) throw new IOException("Gamepad disconnected");
        long now = SystemClock.uptimeMillis();
        if (now - checked >= 250) {
            InputDevice device = (InputDevice) getDevice.invoke(manager, deviceId);
            if (!isOurGamepad(device) || (int) associatedDisplay.invoke(device) != displayId) {
                throw new IOException("Gamepad display changed");
            }
            checked = now;
        }
        write(encode(event, flags, lt, rt, lx, ly, rx, ry));
    }

    @Override public synchronized void close() {
        if (fd != null) {
            if (deviceId >= 0) {
                try { write(encode(event, 0, 0, 0, 0, 0, 0, 0)); }
                catch (Exception ignored) { /* close still unregisters */ }
            }
            try { Os.close(fd); }
            catch (Exception e) { Log.w(TAG, "Gamepad close failed"); }
            fd = null;
            deviceId = -1;
        }
        if (bound) {
            try { removePort.invoke(manager, port); }
            catch (Exception e) { Log.w(TAG, "Gamepad unbind failed"); }
            bound = false;
        }
    }
}
