// SPDX-License-Identifier: GPL-3.0-only
package dev.yunlink.dock;

import android.graphics.PointF;
import android.graphics.RectF;
import android.util.SparseArray;
import java.lang.reflect.InvocationTargetException;
import java.util.HashMap;
import java.util.Map;

/**
 * Android DisplayTopology on the user's authorized shell. The framework owns the
 * tree and the cursor graph. Rearrange a detached copy using Android's algorithm,
 * verify the other screens are stationary, then submit the complete topology.
 * The setter requires android.permission.MANAGE_DISPLAYS.
 */
final class DockTopology {
    private static final float EPS = 0.05f; // dp, tolerate roundoff from physical pixel conversion
    private static final String UNAVAILABLE = "系统未开放扩展显示排列";
    private static final String CHANGED = "屏幕配置已改变，请重新打开显示设置";
    private static final String COLLISION = "此排列会移动其他屏幕，请换一侧或调整偏移";

    private DockTopology() {}

    private static Object manager() throws Exception {
        Class<?> global = Class.forName("android.hardware.display.DisplayManagerGlobal");
        Object dm = global.getMethod("getInstance").invoke(null);
        if (dm == null) throw new IllegalStateException(UNAVAILABLE);
        return dm;
    }

    private static Object topology(Object dm) throws Exception {
        Object t = dm.getClass().getMethod("getDisplayTopology").invoke(dm);
        if (t == null) throw new IllegalStateException(UNAVAILABLE);
        return t;
    }

    @SuppressWarnings("unchecked")
    private static SparseArray<RectF> bounds(Object t) throws Exception {
        return (SparseArray<RectF>) t.getClass().getMethod("getAbsoluteBounds").invoke(t);
    }

    private static RectF panel(SparseArray<RectF> positions, int id) {
        RectF r = positions.get(id);
        if (r == null || r.isEmpty()) {
            throw new IllegalStateException(id == 0 ? "系统未将内屏纳入扩展桌面" :
                    "外屏未加入系统扩展桌面，请检查接线和扩展模式");
        }
        return r;
    }

    private static boolean near(float a, float b) {
        return Math.abs(a - b) <= EPS;
    }

    // Read the target's side and centre offset in Yun Link's coordinate convention.
    static String read(int target) throws Exception {
        if (target <= 0) throw new IllegalArgumentException("请选择外接显示器");
        try {
            SparseArray<RectF> positions = bounds(topology(manager()));
            RectF a = panel(positions, 0);
            RectF b = panel(positions, target);
            boolean commonY = Math.min(a.bottom, b.bottom) > Math.max(a.top, b.top);
            boolean commonX = Math.min(a.right, b.right) > Math.max(a.left, b.left);
            int side;
            if (commonY && near(b.right, a.left)) side = 0;
            else if (commonY && near(b.left, a.right)) side = 1;
            else if (commonX && near(b.bottom, a.top)) side = 2;
            else if (commonX && near(b.top, a.bottom)) side = 3;
            else throw new IllegalStateException("目标屏幕与内屏不相邻");
            float distance = side < 2 ? b.centerY() - a.centerY() : b.centerX() - a.centerX();
            float offset = near(distance, 0) ? 0f : distance / b.width();
            return side + " " + Float.toString(offset);
        } catch (ReflectiveOperationException | SecurityException e) {
            throw new IllegalStateException(reason(e), e);
        }
    }

    private static String reason(Exception e) {
        Throwable why = e instanceof InvocationTargetException ? e.getCause() : e;
        if (why instanceof SecurityException) return "系统未授予显示管理权限";
        if (why instanceof IllegalArgumentException) return "系统拒绝此排列，请检查屏幕连接";
        return UNAVAILABLE;
    }

    // This function only changes the local object returned by the display service.
    // DisplayTopology.rearrange() expects all display IDs and top-left positions in dp.
    private static RectF arrange(Object t, SparseArray<RectF> old, int target,
                                 int side, float offset) throws Exception {
        RectF a = panel(old, 0);
        RectF b = panel(old, target);
        float w = b.width();
        float h = b.height();
        // Ultra-wide screens can otherwise move entirely past an edge. Keep at
        // least 8 dp in common so that the physical cursor has a usable crossing.
        float limit = Math.max(0f, (side < 2 ? a.height() + h : a.width() + w) / 2f - 8f);
        float delta = Math.max(-limit, Math.min(limit, offset * w));
        float x = side == 0 ? a.left - w : side == 1 ? a.right : a.centerX() - w/2 + delta;
        float y = side == 2 ? a.top - h : side == 3 ? a.bottom : a.centerY() - h/2 + delta;
        Map<Integer, PointF> origins = new HashMap<>();
        for (int i = 0; i < old.size(); ++i) {
            RectF r = old.valueAt(i);
            origins.put(old.keyAt(i), new PointF(r.left, r.top));
        }
        origins.put(target, new PointF(x, y));
        t.getClass().getMethod("rearrange", Map.class).invoke(t, origins);
        return new RectF(x, y, x + w, y + h);
    }

    // Compare relative to the tablet rather than assuming it is the tree root.
    private static boolean matches(SparseArray<RectF> old, SparseArray<RectF> actual,
                                   int target, RectF wanted) {
        if (actual.size() != old.size() || actual.get(0) == null) return false;
        float dx = actual.get(0).left - old.get(0).left;
        float dy = actual.get(0).top - old.get(0).top;
        for (int i = 0; i < old.size(); ++i) {
            int id = old.keyAt(i);
            RectF a = id == target ? wanted : old.valueAt(i);
            RectF b = actual.get(id);
            if (b == null || !near(a.left + dx, b.left) || !near(a.top + dy, b.top)
                    || !near(a.width(), b.width()) || !near(a.height(), b.height())) return false;
        }
        return true;
    }

    static String apply(int target, int side, float offset) throws Exception {
        if (target <= 0 || side < 0 || side > 3 || !(offset >= -.38f && offset <= .38f))
            return "无效的显示器或排列参数";
        try {
            Object dm = manager();
            Object snapshot = topology(dm);
            SparseArray<RectF> old = bounds(snapshot);
            Object proposal = snapshot.getClass().getMethod("copy").invoke(snapshot);
            RectF wanted = arrange(proposal, old, target, side, offset);
            if (!matches(old, bounds(proposal), target, wanted)) return COLLISION;
            // The server rejects stale IDs. Also check for concurrent edits before writing.
            if (!snapshot.equals(topology(dm))) return CHANGED;
            if (!matches(old, old, target, wanted)) {
                dm.getClass().getMethod("setDisplayTopology", proposal.getClass())
                        .invoke(dm, proposal);
            }
            if (!matches(old, bounds(topology(dm)), target, wanted))
                return "系统回读与请求不一致，请重新打开显示设置";
            return "OK";
        } catch (IllegalStateException e) {
            return e.getMessage() == null ? UNAVAILABLE : e.getMessage();
        } catch (ReflectiveOperationException | SecurityException e) {
            return reason(e);
        }
    }
}
