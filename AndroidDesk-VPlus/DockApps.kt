// SPDX-License-Identifier: GPL-3.0-only
@file:Suppress("DEPRECATION")
package com.limelight

import android.content.ComponentName
import android.content.Intent
import android.content.pm.ApplicationInfo
import android.content.pm.PackageManager
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Typeface
import android.graphics.drawable.StateListDrawable
import android.os.Build
import android.os.Bundle
import android.text.Editable
import android.text.TextUtils
import android.text.TextWatcher
import android.util.LruCache
import android.view.*
import android.view.inputmethod.EditorInfo
import android.view.inputmethod.InputMethodManager
import android.widget.*
import java.text.Collator
import java.util.concurrent.Executors

/** Read only launchable activities for this Android user. No disk cache, logging or network. */
class DockApps : DockPage() {
    private data class App(val component: ComponentName, val label: String, val info: ApplicationInfo) {
        val launchable get() = component.className.isNotEmpty()
    }

    private val reader = Executors.newSingleThreadExecutor()
    private val images = Executors.newFixedThreadPool(2)
    private val icons = object : LruCache<ComponentName, Bitmap>(8 * 1024 * 1024) {
        override fun sizeOf(key: ComponentName, value: Bitmap) = value.allocationByteCount
    }
    private val apps = Tiles()
    private var catalog = emptyList<App>()
    private var generation = 0
    private var loading = false
    private var failed = false
    private lateinit var root: FrameLayout
    private lateinit var field: EditText
    private lateinit var info: TextView
    private lateinit var empty: TextView
    private lateinit var grid: GridView

    override fun onCreate(state: Bundle?) {
        super.onCreate(state)
        immersiveDock()
        root = object : FrameLayout(this) {
            override fun dispatchKeyEvent(event: KeyEvent): Boolean =
                shortcut(event) || super.dispatchKeyEvent(event)
        }
        root.setOnApplyWindowInsetsListener { v, i ->
            v.setPadding(i.systemWindowInsetLeft, i.systemWindowInsetTop, i.systemWindowInsetRight, i.systemWindowInsetBottom)
            i
        }
        if(!framed)root.addView(WorkspaceSky(this), FrameLayout.LayoutParams(-1, -1))
        val window = col().apply {
            background = box("#F4F8FF", radius = if(framed)0 else 16)
            elevation = px(14).toFloat()
            clipToOutline = true
        }
        root.addView(window, FrameLayout.LayoutParams(-1, -1, Gravity.CENTER))
        root.addOnLayoutChangeListener { v, _, _, _, _, _, _, _, _ ->
            val width = v.width - v.paddingLeft - v.paddingRight
            val margin = if (!framed && width >= px(740) && v.height >= px(460)) px(18) else 0
            val panel = if(framed)width else minOf(px(1230), width - margin * 2)
            val params = window.layoutParams as FrameLayout.LayoutParams
            if (panel > 0 && (params.width != panel || params.topMargin != margin)) {
                params.width = panel
                params.topMargin = margin
                params.bottomMargin = margin
                window.layoutParams = params
            }
        }
        val title = row().apply {
            setPadding(px(12), px(6), px(8), px(6))
            setBackgroundColor(Color.parseColor("#E2EEFD"))
            addView(WorkspaceMark(this@DockApps, "apps"), px(31), px(31))
            addView(words("  安卓应用", 18, ink, true), LinearLayout.LayoutParams(0, -2, 1f))
            addView(control("返回桌面") { finish() })
        }
        if(!framed)window.add(title)
        field = EditText(this).apply {
            background = null
            hint = "搜索应用名或包名"
            isSingleLine = true
            textSize = 15f
            setTextColor(Color.parseColor(ink))
            setHintTextColor(Color.parseColor(muted))
            imeOptions = EditorInfo.IME_ACTION_SEARCH
            setPadding(px(14), 0, 0, 0)
            isSaveEnabled = false
            if (Build.VERSION.SDK_INT >= 26) importantForAutofill = View.IMPORTANT_FOR_AUTOFILL_NO
            addTextChangedListener(object : TextWatcher {
                override fun beforeTextChanged(s: CharSequence?, start: Int, count: Int, after: Int) {}
                override fun onTextChanged(s: CharSequence?, start: Int, before: Int, count: Int) {}
                override fun afterTextChanged(s: Editable?) { filter(reset = true) }
            })
            setOnEditorActionListener { _, action, event ->
                if (action == EditorInfo.IME_ACTION_SEARCH || event?.keyCode == KeyEvent.KEYCODE_ENTER) {
                    if (event == null || event.action == KeyEvent.ACTION_UP) {
                        hideKeyboard()
                        if (apps.count > 0) { grid.requestFocus(); grid.setSelection(0) }
                    }
                    true
                } else false
            }
        }
        val search = row().apply {
            background = box(white, radius = 10)
            addView(field, LinearLayout.LayoutParams(0, px(48), 1f))
            addView(control("清空") { field.text.clear(); field.requestFocus() })
        }
        info = words("", 13, muted)
        window.add(row().apply {
            addView(search, LinearLayout.LayoutParams(0, -2, 1f))
            addView(control("刷新") { refresh() }, LinearLayout.LayoutParams(-2, -2).apply { marginStart = px(8) })
        }, 14)
        window.add(info, 8)
        empty = words("正在读取安卓应用…", 16, muted).apply {
            gravity = Gravity.CENTER
            setPadding(px(18), px(10), px(18), px(10))
        }
        grid = GridView(this).apply {
            numColumns = GridView.AUTO_FIT
            columnWidth = px(108)
            stretchMode = GridView.STRETCH_COLUMN_WIDTH
            horizontalSpacing = px(6)
            verticalSpacing = px(8)
            gravity = Gravity.CENTER_HORIZONTAL
            isVerticalScrollBarEnabled = true
            setPadding(px(4), px(8), px(4), px(14))
            clipToPadding = false
            selector = box("#D5E9FF", radius = 12)
            adapter = apps
            emptyView = empty
            setOnItemClickListener { _, _, position, _ ->
                val app = apps.items.getOrNull(position) ?: return@setOnItemClickListener
                hideKeyboard()
                if(!app.launchable){
                    info.text=app.label+"  ·  "+app.component.packageName+"  ·  没有独立启动入口或已停用"
                } else if(app.component.packageName==packageName){
                    finish()
                } else launchDockApp(Intent.makeMainActivity(app.component).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
            }
        }
        val content = FrameLayout(this).apply {
            addView(grid, FrameLayout.LayoutParams(-1, -1))
            addView(empty, FrameLayout.LayoutParams(-1, -1))
        }
        window.addView(content, LinearLayout.LayoutParams(-1, 0, 1f).apply { topMargin = px(6) })
        window.setPadding(0, 0, 0, px(4))
        for (i in (if(framed)0 else 1) until window.childCount) {
            val child = window.getChildAt(i)
            child.layoutParams = (child.layoutParams as LinearLayout.LayoutParams).apply {
                marginStart = px(14); marginEnd = px(14)
            }
        }
        window.isFocusableInTouchMode = true
        window.requestFocus()
        showDock(root)
        field.setText((state?.getString("filter") ?: intent.getStringExtra("query")).orEmpty())
        field.setSelection(field.length())
    }

    override fun onResume() { super.onResume(); refresh() }

    override fun onSaveInstanceState(out: Bundle) {
        super.onSaveInstanceState(out)
        out.putString("filter", field.text.toString())
    }

    internal override fun insertText(value:String):Boolean {
        if(!::field.isInitialized || inputTarget()==null)return false
        field.requestFocus()
        field.setText(value)
        field.setSelection(field.length())
        return true
    }
    private fun hideKeyboard() {
        (getSystemService(INPUT_METHOD_SERVICE) as InputMethodManager)
            .hideSoftInputFromWindow(field.windowToken, 0)
    }

    // A presentation can be the physical keyboard's target instead of its host Activity.
    override fun dispatchKeyEvent(event: KeyEvent): Boolean {
        if (monitorId != 0 && windowDisplay()==null && ::root.isInitialized && root.isAttachedToWindow &&
            (field.hasFocus() || grid.hasFocus() || event.isPrintingKey || event.keyCode == KeyEvent.KEYCODE_ESCAPE) &&
            root.dispatchKeyEvent(event)) return true
        return super.dispatchKeyEvent(event)
    }

    private fun shortcut(event: KeyEvent): Boolean {
        if (event.keyCode == KeyEvent.KEYCODE_ESCAPE) {
            if (event.action == KeyEvent.ACTION_UP) {
                if (field.text.isNotEmpty()) field.text.clear() else onBackPressed()
            }
            return true
        }
        if (event.isCtrlPressed && event.keyCode == KeyEvent.KEYCODE_F) {
            if (event.action == KeyEvent.ACTION_DOWN) { field.requestFocus(); field.selectAll() }
            return true
        }
        if (!field.hasFocus() && event.isPrintingKey && !event.isCtrlPressed && !event.isAltPressed &&
            !event.isMetaPressed && event.action == KeyEvent.ACTION_DOWN) {
            field.requestFocus()
            field.setSelection(field.length())
        }
        return false
    }

    private fun refresh() {
        if (loading) return
        loading = true
        val ticket = ++generation
        filter(reset = false)
        reader.execute {
            val result = runCatching {
                val pm = packageManager
                val order = Collator.getInstance()
                val launchers=listOf(Intent.CATEGORY_LAUNCHER, Intent.CATEGORY_LEANBACK_LAUNCHER).flatMap { category->
                    pm.queryIntentActivities(Intent(Intent.ACTION_MAIN).addCategory(category),0)
                }.mapNotNull { entry->
                    val a=entry.activityInfo ?: return@mapNotNull null
                    if(!a.exported || !a.enabled || !a.applicationInfo.enabled)return@mapNotNull null
                    val title=runCatching {entry.loadLabel(pm).toString().trim()}.getOrNull()
                    App(ComponentName(a.packageName,a.name),title?.takeIf { it.isNotEmpty() }?:a.packageName,a.applicationInfo)
                }.distinctBy { it.component }
                val known=launchers.map { it.component.packageName }.toHashSet()
                val services=pm.getInstalledApplications(PackageManager.GET_DISABLED_COMPONENTS)
                    .filterNot { it.packageName in known }.map { app->
                        if (Thread.currentThread().isInterrupted) return@execute
                        val title=runCatching{app.loadLabel(pm).toString()}.getOrDefault(app.packageName)
                        App(ComponentName(app.packageName,""),title,app)
                    }
                val sorter=Comparator<App> { x,y->order.compare(x.label,y.label) }
                launchers.sortedWith(sorter)+services.sortedWith(sorter)
            }
            runOnUiThread {
                if (isFinishing || isDestroyed || generation != ticket) return@runOnUiThread
                loading = false
                failed = result.isFailure
                catalog = result.getOrDefault(emptyList())
                android.util.Log.i("YunDock","Local packages="+catalog.distinctBy { it.component.packageName }.size+
                    " launcher entries="+catalog.count { it.launchable })
                icons.evictAll()
                filter(reset = false)
            }
        }
    }

    private fun filter(reset: Boolean) {
        val q = field.text.toString().trim()
        val visible = if (q.isEmpty()) catalog else catalog.filter {
            it.label.contains(q, true) || it.component.packageName.contains(q, true)
        }
        info.text = when {
            loading -> "正在读取本机应用…"
            q.isEmpty() -> "本机 ${catalog.distinctBy { it.component.packageName }.size} 个应用包  ·  ${catalog.count {it.launchable}} 个启动入口  ·  无入口组件排在末尾  ·  Ctrl + F 搜索"
            else -> "找到 ${visible.size} 项  ·  Esc 清空搜索"
        }
        empty.text = when {
            loading -> "正在读取本机应用…"
            failed || catalog.isEmpty() -> "系统没有返回可启动的安卓应用。\n请在系统设置中检查 Yun Link 的「读取应用列表」权限，然后点刷新。"
            else -> "没有找到匹配的应用，请换个名称或清空搜索。"
        }
        apps.items = visible
        apps.notifyDataSetChanged()
        if (reset) grid.setSelection(0)
    }

    private fun row() = LinearLayout(this).apply { gravity = Gravity.CENTER_VERTICAL }
    private fun words(label: String, sp: Int, tint: String, bold: Boolean = false) = TextView(this).apply {
        text = label
        textSize = sp.toFloat()
        setTextColor(Color.parseColor(tint))
        if (bold) typeface = Typeface.DEFAULT_BOLD
        gravity = Gravity.CENTER_VERTICAL
    }
    private fun control(label: String, action: () -> Unit) = words(label, 14, "#075DCB", true).apply {
        gravity = Gravity.CENTER
        minHeight = px(48)
        setPadding(px(12), px(6), px(12), px(6))
        isFocusable = true
        background = StateListDrawable().apply {
            addState(intArrayOf(android.R.attr.state_pressed), box("#BEDBFF", radius = 9))
            addState(intArrayOf(android.R.attr.state_focused), box("#CDE4FF", radius = 9))
            addState(intArrayOf(android.R.attr.state_hovered), box("#DDEEFF", radius = 9))
            addState(intArrayOf(), box("#EBF3FF", radius = 9))
        }
        setOnClickListener { action() }
    }

    // GridView recycles cells. Bind a result only if the cell still represents the same component.
    private inner class Tile : LinearLayout(this@DockApps) {
        val icon = ImageView(context)
        val title = words("", 14, ink)
        @Volatile var bound: App? = null
        init {
            orientation = VERTICAL
            gravity = Gravity.CENTER_HORIZONTAL
            setPadding(px(5), px(12), px(5), px(7))
            addView(icon, px(50), px(50))
            title.apply {
                gravity = Gravity.CENTER_HORIZONTAL
                minLines = 2
                maxLines = 2
                ellipsize = TextUtils.TruncateAt.END
                setPadding(0, px(7), 0, 0)
            }
            addView(title, LayoutParams(-1, -2))
            if (Build.VERSION.SDK_INT >= 24) pointerIcon = PointerIcon.getSystemIcon(context, PointerIcon.TYPE_HAND)
        }
    }

    private inner class Tiles : BaseAdapter() {
        var items = emptyList<App>()
        override fun getCount() = items.size
        override fun getItem(position: Int) = items[position]
        override fun getItemId(position: Int) = position.toLong()
        override fun getView(position: Int, recycled: View?, parent: ViewGroup): View {
            val tile = recycled as? Tile ?: Tile()
            val app = getItem(position)
            tile.bound = app
            tile.title.text = if(app.launchable)app.label else app.label+" · 无入口"
            tile.alpha=if(app.launchable)1f else 0.64f
            tile.contentDescription = app.label
            val cached = icons.get(app.component)
            tile.icon.setImageBitmap(cached)
            if (cached == null && !images.isShutdown) {
                val size = px(50).coerceIn(32, 192)
                images.execute {
                    if (tile.bound !== app) return@execute
                    val bitmap = runCatching {
                        val icon = app.info.loadIcon(packageManager).mutate()
                        Bitmap.createBitmap(size, size, Bitmap.Config.ARGB_8888).also {
                            icon.setBounds(0, 0, size, size)
                            icon.draw(Canvas(it))
                        }
                    }.getOrNull()
                    runOnUiThread {
                        if (isDestroyed || isFinishing || tile.bound !== app) return@runOnUiThread
                        if (bitmap != null) {
                            icons.put(app.component, bitmap)
                            tile.icon.setImageBitmap(bitmap)
                        } else tile.icon.setImageResource(android.R.drawable.sym_def_app_icon)
                    }
                }
            }
            return tile
        }
    }

    override fun onDestroy() {
        generation++
        reader.shutdownNow()
        images.shutdownNow()
        icons.evictAll()
        super.onDestroy()
    }
}
