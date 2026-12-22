// SPDX-License-Identifier: GPL-3.0-only
package com.limelight

import android.content.BroadcastReceiver
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.content.SharedPreferences
import android.content.pm.ApplicationInfo
import android.content.pm.PackageManager
import android.content.pm.ResolveInfo
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.graphics.drawable.StateListDrawable
import android.os.Build
import android.os.Handler
import android.os.Looper
import android.os.Process
import android.os.UserHandle
import android.text.Editable
import android.text.InputType
import android.text.TextUtils
import android.text.TextWatcher
import android.util.LruCache
import android.view.Gravity
import android.view.KeyEvent
import android.view.MotionEvent
import android.view.PointerIcon
import android.view.View
import android.view.ViewGroup
import android.view.inputmethod.EditorInfo
import android.widget.BaseAdapter
import android.widget.EditText
import android.widget.FrameLayout
import android.widget.GridView
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.TextView
import java.text.Collator
import java.util.concurrent.ExecutorService
import java.util.concurrent.Executors
import kotlin.math.roundToInt

/** Only ordered launcher component names are saved. Icons and labels stay in memory. */
internal class DockPins(
    private val context: Context,
    private val launch: (String) -> Unit,
    private val onChange: () -> Unit
) {
    private data class Entry(val id: ComponentName, val title: String, val info: ResolveInfo)
    private val app = context.applicationContext
    private val prefs = app.dockPrefs()
    private val key = "taskbar.launchers.v1"
    private val main = Handler(Looper.getMainLooper())
    private val density = context.resources.displayMetrics.density
    private fun px(n: Int) = (n * density).roundToInt()
    private val blue = "#075ECC"
    private val ink = "#142B48"
    private val muted = "#516984"
    private var worker: ExecutorService? = null
    private var watching = false
    private var loading = false
    private var failed = false
    private var generation = 0
    private var panel: Editor? = null
    private var catalog = emptyMap<ComponentName, Entry>()
    private var pinned = emptyList<ComponentName>()
    private val icons = object : LruCache<ComponentName, Bitmap>(6 * 1024 * 1024) {
        override fun sizeOf(key: ComponentName, value: Bitmap) = value.allocationByteCount
    }

    private fun saved() = prefs.getString(key, null).orEmpty().lineSequence()
        .mapNotNull(ComponentName::unflattenFromString).distinct().toList()
    private fun save(ids: List<ComponentName>) {
        if (ids != pinned) prefs.edit().putString(key, ids.joinToString("\n") { it.flattenToString() }).apply()
    }
    private val changes = SharedPreferences.OnSharedPreferenceChangeListener { _, changed ->
        if (worker != null && (changed == key || changed == null)) {
            pinned = saved()
            if (pinned.any { it !in catalog } && !loading) refresh()
            panel?.filter()
            onChange()
        }
    }
    private val rescan = Runnable { refresh() }
    private val packages = object : BroadcastReceiver() {
        override fun onReceive(context: Context, intent: Intent) {
            main.removeCallbacks(rescan)
            main.postDelayed(rescan, 350)
        }
    }

    @Suppress("DEPRECATION")
    private fun start() {
        if (worker != null) return
        worker = Executors.newFixedThreadPool(2)
        prefs.registerOnSharedPreferenceChangeListener(changes)
        pinned = saved()
        val filter = IntentFilter().apply {
            addAction(Intent.ACTION_PACKAGE_ADDED)
            addAction(Intent.ACTION_PACKAGE_REMOVED)
            addAction(Intent.ACTION_PACKAGE_CHANGED)
            addDataScheme("package")
        }
        watching = runCatching {
            if (Build.VERSION.SDK_INT >= 33) app.registerReceiver(packages, filter, Context.RECEIVER_NOT_EXPORTED)
            else app.registerReceiver(packages, filter)
        }.isSuccess
        if (pinned.isNotEmpty()) refresh()
    }

    @Suppress("DEPRECATION")
    private fun refresh() {
        val job = worker ?: return
        if (panel == null && pinned.isEmpty()) return
        val current = ++generation
        loading = true
        panel?.filter()
        job.execute {
            val result = runCatching {
                val pm = app.packageManager
                val order = Collator.getInstance()
                listOf(Intent.CATEGORY_LAUNCHER, Intent.CATEGORY_LEANBACK_LAUNCHER).flatMap { category ->
                    pm.queryIntentActivities(Intent(Intent.ACTION_MAIN).addCategory(category), 0)
                }.mapNotNull { entry ->
                    if (Thread.currentThread().isInterrupted) return@execute
                    val a = entry.activityInfo ?: return@mapNotNull null
                    val info = a.applicationInfo ?: return@mapNotNull null
                    if (!a.enabled || !a.exported || !info.enabled || a.packageName == app.packageName)
                        return@mapNotNull null
                    if (Build.VERSION.SDK_INT >= 24 && (info.flags and ApplicationInfo.FLAG_SUSPENDED != 0 ||
                            UserHandle.getUserHandleForUid(info.uid) != Process.myUserHandle())) return@mapNotNull null
                    if (!a.permission.isNullOrEmpty() &&
                        pm.checkPermission(a.permission, app.packageName) != PackageManager.PERMISSION_GRANTED)
                        return@mapNotNull null
                    val name = runCatching { entry.loadLabel(pm).toString().trim() }.getOrNull()
                    Entry(ComponentName(a.packageName, a.name), name?.takeIf { it.isNotEmpty() } ?: a.packageName, entry)
                }.distinctBy { it.id }.sortedWith { a, b -> order.compare(a.title, b.title) }.associateBy { it.id }
            }
            main.post {
                if (worker !== job || current != generation) return@post
                failed = result.isFailure
                loading = false
                // A temporary package visibility restriction must not erase saved favorites.
                catalog = result.getOrDefault(emptyMap())
                icons.evictAll()
                panel?.filter()
                onChange()
            }
        }
    }

    fun dispose() {
        main.removeCallbacks(rescan)
        prefs.unregisterOnSharedPreferenceChangeListener(changes)
        if (watching) app.unregisterReceiver(packages)
        watching = false
        worker?.shutdownNow()
        worker = null
        panel = null
        loading = false
        catalog = emptyMap()
        icons.evictAll()
    }

    private fun bind(image: ImageView, entry: Entry) {
        image.tag = entry
        icons.get(entry.id)?.let { image.setImageBitmap(it); return }
        image.setImageResource(android.R.drawable.sym_def_app_icon)
        val job = worker ?: return
        job.execute {
            val bitmap = runCatching {
                val side = px(42).coerceIn(42, 168)
                val drawable = entry.info.loadIcon(app.packageManager).mutate()
                Bitmap.createBitmap(side, side, Bitmap.Config.ARGB_8888).also {
                    drawable.setBounds(0, 0, side, side)
                    drawable.draw(Canvas(it))
                }
            }.getOrNull() ?: return@execute
            main.post {
                if (worker !== job || catalog[entry.id] !== entry) return@post
                icons.put(entry.id, bitmap)
                if (image.tag === entry) image.setImageBitmap(bitmap)
            }
        }
    }

    private fun round(fill: String, radius: Int = 10, border: String? = null) = GradientDrawable().apply {
        setColor(Color.parseColor(fill))
        cornerRadius = px(radius).toFloat()
        if (border != null) setStroke(density.roundToInt().coerceAtLeast(1), Color.parseColor(border))
    }
    private fun surface(fill: String = "#00000000", edge: String? = null) = StateListDrawable().apply {
        addState(intArrayOf(android.R.attr.state_pressed), round("#C8E2FF"))
        addState(intArrayOf(android.R.attr.state_focused), round("#E3F0FF", border = blue))
        addState(intArrayOf(android.R.attr.state_hovered), round("#E3F0FF", border = "#B1D4FD"))
        addState(intArrayOf(), round(fill, border = edge))
    }
    private fun View.action(label: String, click: () -> Unit) {
        contentDescription = label
        isFocusable = true
        if (Build.VERSION.SDK_INT >= 24) pointerIcon = PointerIcon.getSystemIcon(context, PointerIcon.TYPE_HAND)
        setOnClickListener { click() }
    }
    fun buttons(): List<View> {
        start()
        return pinned.mapNotNull { id ->
            val entry = catalog[id] ?: return@mapNotNull null
            FrameLayout(context).apply {
                tag = id
                val icon = ImageView(context)
                bind(icon, entry)
                addView(icon, FrameLayout.LayoutParams(px(30), px(30), Gravity.CENTER))
                background = surface()
                action(entry.title) {
                    if (id in pinned && id in catalog) launch("native:" + id.flattenToString())
                }
                if (Build.VERSION.SDK_INT >= 26) tooltipText = entry.title
                fun unpin(): Boolean {
                    save(pinned - id)
                    return true
                }
                setOnLongClickListener { unpin() }
                if (Build.VERSION.SDK_INT >= 23) setOnContextClickListener { unpin() }
                // Some Android mouse bridges deliver only a secondary DOWN/UP pair.
                var secondary = false
                setOnTouchListener { _, e ->
                    if (e.actionMasked == MotionEvent.ACTION_DOWN) {
                        secondary = e.buttonState and MotionEvent.BUTTON_SECONDARY != 0
                    }
                    if (!secondary) false else {
                        if (e.actionMasked == MotionEvent.ACTION_UP || e.actionMasked == MotionEvent.ACTION_CANCEL) {
                            secondary = false
                            if (e.actionMasked == MotionEvent.ACTION_UP && e.x >= 0 && e.x < width &&
                                e.y >= 0 && e.y < height && id in pinned) unpin()
                        }
                        true
                    }
                }
            }
        }
    }

    private fun label(value: String, size: Int, color: String = ink, strong: Boolean = false) =
        TextView(context).apply {
            text = value
            textSize = size.toFloat()
            setTextColor(Color.parseColor(color))
            typeface = if (strong) Typeface.create("sans-serif-medium", Typeface.NORMAL) else Typeface.DEFAULT
            includeFontPadding = false
            gravity = Gravity.CENTER_VERTICAL
            ellipsize = TextUtils.TruncateAt.END
            maxLines = 1
        }
    private fun line() = LinearLayout(context).apply { gravity = Gravity.CENTER_VERTICAL }
    private fun LinearLayout.put(view: View, w: Int, h: Int, gap: Int = 0, weight: Float = 0f) {
        addView(view, LinearLayout.LayoutParams(w, h, weight).apply {
            if (orientation == LinearLayout.HORIZONTAL) leftMargin = px(gap) else topMargin = px(gap)
        })
    }
    private fun iconButton(symbol: DockSymbol, name: String, click: () -> Unit) =
        FrameLayout(context).apply {
            addView(DockIcon(context, symbol, blue), FrameLayout.LayoutParams(px(18), px(18), Gravity.CENTER))
            background = surface()
            action(name, click)
        }
    private fun switch(id: ComponentName) {
        if (id in pinned) save(pinned - id)
        else if (id in catalog) save(pinned + id)
    }
    private fun move(id: ComponentName, by: Int) {
        val movable = pinned.filter { it in catalog }
        val from = movable.indexOf(id)
        val to = movable.getOrNull(from + by) ?: return
        if (from >= 0) save(pinned.toMutableList().apply { java.util.Collections.swap(this, indexOf(id), indexOf(to)) })
    }

    fun editor(close: () -> Unit): View = Editor(close)

    private inner class Editor(private val close: () -> Unit) : LinearLayout(this@DockPins.context) {
        private var favorites = false
        private val search = EditText(context)
        private val clear = iconButton(DockSymbol.X, "清空搜索") { search.text.clear(); search.requestFocus() }
        private val all = label("全部应用", 14, blue, true)
        private val saved = label("已固定", 14, blue, true)
        private val status = label("", 13, muted)
        private val hint = label("", 14, muted).apply { gravity = Gravity.CENTER; maxLines = 4 }
        private val grid = GridView(context)
        private val choices = Choices()
        private val footer = line()
        private val query get() = search.text.toString().trim()

        init {
            orientation = VERTICAL
            setPadding(px(17), px(12), px(17), px(12))
            background = round("#F5F9FF", 17, "#FFFFFF")
            clipToOutline = true
            isClickable = true
            val heading = line()
            heading.put(label("固定到任务栏", 19, ink, true), 0, -1, 4, 1f)
            heading.put(iconButton(DockSymbol.RESET, "刷新应用列表") { refresh() }, px(40), -1)
            heading.put(iconButton(DockSymbol.X, "关闭") { close() }, px(40), -1, 4)
            put(heading, -1, px(40))

            val box = line()
            box.background = round("#FFFFFF", 10, "#CBDCF0")
            box.setPadding(px(12), 0, px(3), 0)
            box.put(object : View(context) {
                private val paint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
                    color = Color.parseColor(muted)
                    style = Paint.Style.STROKE
                    strokeWidth = density * 1.8f
                    strokeCap = Paint.Cap.ROUND
                }
                override fun onDraw(c: Canvas) {
                    c.drawCircle(px(8).toFloat(), px(8).toFloat(), px(6).toFloat(), paint)
                    c.drawLine(px(13).toFloat(), px(13).toFloat(), px(18).toFloat(), px(18).toFloat(), paint)
                }
            }, px(20), px(20))
            search.apply {
                tag = "yun_pin_search"
                hint = "搜索应用名称或包名"
                textSize = 15f
                inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS
                setSingleLine()
                // A private Presentation has no IME. The dock's own text entry,
                // hardware keyboard and Win keycaps all feed this same field.
                showSoftInputOnFocus = false
                isSaveEnabled = false
                imeOptions = EditorInfo.IME_ACTION_SEARCH or EditorInfo.IME_FLAG_NO_EXTRACT_UI
                setTextColor(Color.parseColor(ink))
                setHintTextColor(Color.parseColor(muted))
                background = null
                setPadding(0, 0, 0, 0)
                if (Build.VERSION.SDK_INT >= 26) importantForAutofill = IMPORTANT_FOR_AUTOFILL_NO
                setOnEditorActionListener { _, _, _ -> grid.requestFocusFromTouch(); true }
                addTextChangedListener(object : TextWatcher {
                    override fun beforeTextChanged(s: CharSequence?, start: Int, count: Int, after: Int) {}
                    override fun onTextChanged(s: CharSequence?, start: Int, before: Int, count: Int) {}
                    override fun afterTextChanged(s: Editable?) { filter(true) }
                })
            }
            box.put(search, 0, -1, 9, 1f)
            box.put(clear, px(36), px(36))
            put(box, -1, px(44), 9)
            val tabs = line()
            all.gravity = Gravity.CENTER
            saved.gravity = Gravity.CENTER
            all.action("全部应用") { tab(false) }
            saved.action("已固定的应用") { tab(true) }
            tabs.put(all, px(88), -1)
            tabs.put(saved, px(108), -1, 6)
            status.gravity = Gravity.END or Gravity.CENTER_VERTICAL
            tabs.put(status, 0, -1, 6, 1f)
            put(tabs, -1, px(36), 10)

            grid.apply {
                columnWidth = px(232)
                stretchMode = GridView.STRETCH_COLUMN_WIDTH
                horizontalSpacing = px(8)
                verticalSpacing = px(7)
                numColumns = GridView.AUTO_FIT
                selector = android.graphics.drawable.ColorDrawable(Color.TRANSPARENT)
                adapter = choices
                setOnItemClickListener { _, _, pos, _ -> choices.items.getOrNull(pos)?.let { switch(it.id) } }
            }
            val body = FrameLayout(context)
            body.addView(grid, FrameLayout.LayoutParams(-1, -1))
            body.addView(hint, FrameLayout.LayoutParams(-1, -1))
            put(body, -1, 0, 10, 1f)
            footer.put(label("更改自动保存，右键或长按图标可取消固定", 13, muted), 0, -1, 2, 1f)
            footer.put(label("完成", 14, "#FFFFFF", true).apply {
                gravity = Gravity.CENTER
                background = StateListDrawable().apply {
                    addState(intArrayOf(android.R.attr.state_pressed), round("#064B9E"))
                    addState(intArrayOf(android.R.attr.state_hovered), round("#1976DB"))
                    addState(intArrayOf(android.R.attr.state_focused), round("#0958B2", border = "#80BFFF"))
                    addState(intArrayOf(), round(blue))
                }
                action("完成") { close() }
            }, px(86), px(39), 8)
            put(footer, -1, px(41), 10)
        }

        override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
            footer.visibility = if (MeasureSpec.getSize(heightMeasureSpec) < px(320)) GONE else VISIBLE
            super.onMeasure(widthMeasureSpec, heightMeasureSpec)
        }
        override fun onAttachedToWindow() {
            super.onAttachedToWindow()
            panel = this
            start()
            search.requestFocusFromTouch()
            if (!loading) refresh() else filter()
        }
        override fun onDetachedFromWindow() {
            if (panel === this) panel = null
            super.onDetachedFromWindow()
        }
        override fun dispatchKeyEvent(event: KeyEvent): Boolean {
            if (event.keyCode == KeyEvent.KEYCODE_ESCAPE) {
                if (event.action == KeyEvent.ACTION_UP) {
                    if (query.isNotEmpty()) search.text.clear() else close()
                }
                return true
            }
            if (event.keyCode == KeyEvent.KEYCODE_F && event.isCtrlPressed) {
                search.requestFocusFromTouch()
                search.selectAll()
                return true
            }
            if (!search.hasFocus() && event.action == KeyEvent.ACTION_DOWN && event.isPrintingKey &&
                !event.isCtrlPressed && !event.isMetaPressed && !event.isAltPressed) search.requestFocusFromTouch()
            return super.dispatchKeyEvent(event)
        }
        private fun tab(onlyPinned: Boolean) {
            favorites = onlyPinned
            grid.numColumns = if (favorites) 1 else GridView.AUTO_FIT
            filter(true)
        }
        fun filter(reset: Boolean = false) {
            val term = query
            val pins = pinned.mapNotNull { catalog[it] }
            clear.visibility = if (search.text.isEmpty()) INVISIBLE else VISIBLE
            saved.text = "已固定  " + pins.size
            all.background = if (favorites) surface() else surface("#DFEDFF", "#BDD9FF")
            saved.background = if (favorites) surface("#DFEDFF", "#BDD9FF") else surface()
            all.isSelected = !favorites
            saved.isSelected = favorites
            val source = if (favorites) pins else catalog.values
            choices.items = source.filter { term.isEmpty() || it.title.contains(term, true) ||
                it.id.packageName.contains(term, true) || it.id.className.contains(term, true) }
            status.text = when {
                loading -> "正在读取…"
                favorites && term.isEmpty() -> "用箭头调整顺序"
                else -> "${choices.count} 项"
            }
            hint.visibility = if (choices.count == 0) VISIBLE else GONE
            hint.text = when {
                loading -> "正在读取本机应用…"
                failed || catalog.isEmpty() -> "未能读取可启动的应用。请检查应用列表权限，再点右上角刷新。"
                term.isNotEmpty() -> "未找到匹配的应用"
                else -> "还没有固定应用，请在「全部应用」中勾选。"
            }
            choices.notifyDataSetChanged()
            if (reset) grid.setSelection(0)
        }

        private inner class Choices : BaseAdapter() {
            var items = emptyList<Entry>()
            override fun getCount() = items.size
            override fun getItem(position: Int) = items[position]
            override fun getItemId(position: Int) = position.toLong()
            override fun getView(position: Int, convertView: View?, parent: ViewGroup): View {
                val item = getItem(position)
                val selected = item.id in pinned
                val row = (convertView as? LinearLayout) ?: line()
                row.removeAllViews()
                row.layoutParams = android.widget.AbsListView.LayoutParams(-1, px(61))
                row.setPadding(px(11), 0, px(12), 0)
                row.background = if (selected) surface("#EAF3FF", "#A1C9FF") else surface("#FFFFFF", "#E0E9F4")
                row.contentDescription = item.title + if (selected) "，已固定，点击取消" else "，点击固定"
                if (Build.VERSION.SDK_INT >= 24) row.pointerIcon = PointerIcon.getSystemIcon(context, PointerIcon.TYPE_HAND)
                row.put(ImageView(context).also { bind(it, item) }, px(35), px(35))
                val title = line().apply { orientation = VERTICAL }
                title.put(label(item.title, 14, ink, true), -1, px(23))
                title.put(label(item.id.packageName, 12, muted), -1, px(19))
                row.put(title, 0, -2, 10, 1f)
                if (favorites && query.isEmpty() && items.size > 1) {
                    for (step in listOf(-1, 1)) {
                        val arrow = iconButton(DockSymbol.NEXT, if (step < 0) "前移" else "后移") { move(item.id, step) }
                        arrow.rotation = if (step < 0) 180f else 0f
                        arrow.isFocusable = false
                        arrow.isEnabled = position + step in items.indices
                        arrow.alpha = if (arrow.isEnabled) 1f else .3f
                        row.put(arrow, px(36), px(40))
                    }
                }
                val check = FrameLayout(context)
                check.background = if (selected) round(blue, 6) else round("#FFFFFF", 6, "#91ABCB")
                if (selected) check.addView(DockIcon(context, DockSymbol.CHECK, "#FFFFFF"),
                    FrameLayout.LayoutParams(px(15), px(15), Gravity.CENTER))
                row.put(check, px(21), px(21), 8)
                return row
            }
        }
    }
}
