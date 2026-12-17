// SPDX-License-Identifier: GPL-3.0-only
package com.limelight

import com.limelight.gamemenu.BitrateCardController as Bitrate
import java.math.BigDecimal

/** Non-visual rules extracted from the V+ 94bcac94 display-wide HDR capability check. */
internal object DeskQuality {
    fun hdrModes(hdr10:Boolean, plus:Boolean, hlg:Boolean, dolby:Boolean,
                 pyro:Boolean, vivid:Boolean):List<String> = buildList {
        if(!hdr10 && !plus && !hlg)return@buildList
        if(hdr10 || plus)add("1")
        if(plus || (pyro && hdr10))add("3")
        if(hlg)add("2")
        if(pyro){
            if(vivid && (hdr10 || plus))add("6")
            if(vivid && hlg)add("7")
            if(hdr10 || plus)add("4")
            if(hlg)add("5")
        } else if(dolby){add("4");add("5")}
    }
    // Preserve the engine's segmented scale and its full 0.5–800 Mbps settings range.
    val lastTick get()=Bitrate.maxProgressFor(true)
    fun fromTick(tick:Int)=Bitrate.progressToBitrateKbps(tick,lastTick)
    fun toTick(kbps:Int)=Bitrate.bitrateToProgress(kbps,lastTick)

    fun format(value:Int,divisor:Int):String=
        BigDecimal(value).divide(BigDecimal(divisor)).stripTrailingZeros().toPlainString()
    fun parse(raw:String,divisor:Int,low:Int,high:Int,step:Int):Int? {
        val clean=raw.trim().replace(',','.')
        if(!Regex("[+-]?(?:[0-9]+(?:[.][0-9]*)?|[.][0-9]+)").matches(clean))return null
        val v=runCatching {BigDecimal(clean).multiply(BigDecimal(divisor)).intValueExact()}.getOrNull()
        return v?.takeIf {it in low..high && (it-low)%step==0}
    }
}
