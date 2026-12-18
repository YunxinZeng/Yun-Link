// Yun Link changes to scrcpy (Apache-2.0). Runs on the existing ordered controller thread.
package com.genymobile.scrcpy;

import android.content.ClipData;
import android.content.ClipDescription;
import android.content.ClipboardManager;
import android.os.Build;
import android.os.PersistableBundle;
import android.view.KeyEvent;
import com.genymobile.scrcpy.device.Device;
import com.genymobile.scrcpy.wrappers.ServiceManager;

public final class DeskText {
    static final String LOCAL = "dev.androiddesk.input.local";
    static final String SENSITIVE = "android.content.extra.IS_SENSITIVE";

    static void mark(ClipData data, boolean sensitive) {
        ClipDescription d = data.getDescription();
        PersistableBundle flags = d.getExtras() == null ? new PersistableBundle() : new PersistableBundle(d.getExtras());
        flags.putBoolean(LOCAL, true);
        if (sensitive) flags.putBoolean(SENSITIVE, true);
        d.setExtras(flags);
    }

    // A hardware key map cannot express an IME commit. Reuse scrcpy's PASTE operation,
    // wait for its target and restore only if the user has not copied something else.
    public static boolean commit(String text, int displayId) {
        if (text == null || text.isEmpty()) return true;
        if (Build.VERSION.SDK_INT < 28 || ServiceManager.getClipboardManager() == null) return false;
        ClipboardManager manager = ServiceManager.getClipboardManager().system();
        ClipData before;
        String tag = "Yun Link-" + java.util.UUID.randomUUID();
        try {
            before = manager.getPrimaryClip();
            if (before == null && manager.hasPrimaryClip()) return false;
            // An existing URI/intent grant may not be re-grantable by the shell.
            if (before != null) {
                for (int i = 0; i < before.getItemCount(); i++) {
                    ClipData.Item item = before.getItemAt(i);
                    if (item.getIntent() != null) return false;
                    // The companion explicitly grants this process access to its own cache.
                    if (item.getUri()!=null && !"dev.androiddesk.client.parity.desktopclip".equals(item.getUri().getAuthority())) return false;
                }
            }
            ClipData clip = ClipData.newPlainText(tag, text);
            mark(clip, true);
            manager.setPrimaryClip(clip);
        } catch (RuntimeException denied) {
            return false;
        }
        try {

            ClipDescription d = manager.getPrimaryClipDescription();
            if (d == null || !tag.contentEquals(d.getLabel())) return false;
            return Device.pressReleaseKeycode(KeyEvent.KEYCODE_PASTE, displayId, Device.INJECT_MODE_WAIT_FOR_FINISH);
        } finally {
            // Some IMEs deliver PASTE to the editor on the next frame.
            android.os.SystemClock.sleep(32);
            try {
                ClipDescription d = manager.getPrimaryClipDescription();
                if (d != null && tag.contentEquals(d.getLabel())) {
                    if (before == null) manager.clearPrimaryClip();
                    else {
                        mark(before, false);
                        manager.setPrimaryClip(before);
                    }
                }
            } catch (RuntimeException ignored) {
                // Never retry input or overwrite a later user copy.
            }
        }
    }
}
