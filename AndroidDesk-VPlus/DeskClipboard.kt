// SPDX-License-Identifier: GPL-3.0-only
package com.limelight

import android.content.*
import android.graphics.*
import android.os.Bundle
import android.view.Gravity
import android.view.View
import android.view.WindowManager
import android.widget.*

/** Explicit clipboard actions only. No polling or history on the handset. */
class DeskClipboard:DeskPage() {
    private var ticket=0
    override fun onCreate(state:Bundle?){
        super.onCreate(state)
        window.setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE)
        window.statusBarColor=Color.TRANSPARENT
        if(android.os.Build.VERSION.SDK_INT>=23)window.decorView.systemUiVisibility=View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR
        val scroll=ScrollView(this).apply{
            setBackgroundColor(Color.parseColor("#F1F5FC"))
            setOnApplyWindowInsetsListener {v,i->
                v.setPadding(i.systemWindowInsetLeft,i.systemWindowInsetTop,i.systemWindowInsetRight,i.systemWindowInsetBottom)
                i
            }
        }
        val main=pageColumn(if(wide)26 else 16,740)
        scroll.addView(main,FrameLayout.LayoutParams(-1,-2,Gravity.CENTER_HORIZONTAL))
        setContentView(scroll)
        main.action("‹  返回工作台"){finish()}
        main.label("共享剪贴板",26,ink,true,18)
        main.label("在 Windows 的「悬浮球与剪贴板」里选中本机，开启本次共享。已授权的 USB 或无线调试连接可同步之后复制的文字和图片。",15,muted,gap=10)
        val card=col(18).apply{background=box(white)}
        main.add(card,18)
        val edit=EditText(this).apply {
            hint="点击输入，或从剪贴板粘贴文字"
            setTextColor(Color.parseColor(ink)); setHintTextColor(Color.parseColor(muted))
            textSize=17f;minLines=3;maxLines=7;gravity=Gravity.TOP
            isSaveEnabled=false
            if(android.os.Build.VERSION.SDK_INT>=26) importantForAutofill=View.IMPORTANT_FOR_AUTOFILL_NO
        }
        card.add(edit,0)
        val status=card.label("仅在点按下方按钮时读取或复制。",14,muted,gap=8)
        val manager=getSystemService(CLIPBOARD_SERVICE) as ClipboardManager
        val image=ImageView(this).apply {adjustViewBounds=true;maxHeight=px(280);visibility=View.GONE;contentDescription="剪贴板图片"}
        card.action("复制文字",true,14){
            if(edit.text.isEmpty())status.text="请先输入文字"
            else {
                manager.setPrimaryClip(ClipData.newPlainText(getString(R.string.app_label),edit.text.toString()))
                status.text="已复制到本机，跨端结果请在电脑确认"
            }
        }
        var received:android.net.Uri?=null
        card.action("复制这张图片"){
            val current=received
            if(current!=null){
                runCatching{manager.setPrimaryClip(ClipData.newUri(contentResolver,getString(R.string.app_label),current))}
                    .onSuccess{status.text="已将图片复制到本机"}
                    .onFailure{status.text="访问已过期，请重新复制图片"}
            }
        }
        val again=card.getChildAt(card.childCount-1).apply{visibility=View.GONE}
        card.action("粘贴文字或查看图片"){
            received=null;again.visibility=View.GONE
            val token=++ticket
            image.visibility=View.GONE;image.setImageDrawable(null)
            val clip=runCatching{manager.primaryClip}.getOrNull()
            val item=clip?.takeIf{it.itemCount>0}?.getItemAt(0)
            val uri=item?.uri
            val value=item?.text
            if(uri!=null && uri.scheme=="content" && clip?.description?.hasMimeType("image/*")==true){
                status.text="正在读取图片…"
                Thread{
                    val bitmap=runCatching{
                        val opt=BitmapFactory.Options().apply{inJustDecodeBounds=true;inSampleSize=1}
                        contentResolver.openInputStream(uri)?.use{BitmapFactory.decodeStream(it,null,opt)}
                        require(opt.outWidth in 1..16384 && opt.outHeight in 1..16384)
                        opt.inJustDecodeBounds=false
                        while(maxOf(opt.outWidth,opt.outHeight)/opt.inSampleSize>1536)opt.inSampleSize*=2
                        contentResolver.openInputStream(uri)?.use{BitmapFactory.decodeStream(it,null,opt)}
                    }.getOrNull()
                    runOnUiThread{
                        if(!isFinishing&&!isDestroyed&&ticket==token){
                            received=if(bitmap!=null)uri else null
                            again.visibility=if(received!=null)View.VISIBLE else View.GONE
                            image.setImageBitmap(bitmap)
                            image.visibility=if(bitmap==null)View.GONE else View.VISIBLE
                            status.text=if(bitmap==null)"无法读取图片，请重新复制" else "已读取本机剪贴板图片"
                        }
                    }
                }.start()
            }else if(value!=null){
                edit.setText(value.toString());edit.setSelection(edit.length());status.text="已粘贴到输入框"
            }else status.text="没有可用的文字或图片"
        }
        card.add(image,12)
        card.removeView(again);card.add(again,10)
        main.label("关闭电脑端共享即可停止同步。退出本页会清空输入框，不会清除系统剪贴板。请勿复制密码或验证码。",14,muted,gap=15)
    }
    override fun onDestroy(){ticket++;super.onDestroy()}
}
