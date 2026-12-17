package com.limelight

import org.junit.Assert.*
import org.junit.Test
import java.io.File

class DeskQualityTest {
    @Test fun allTicksMatchTheTransportScale(){
        val ticks=(0..DeskQuality.lastTick).map(DeskQuality::fromTick)
        assertEquals(500,ticks.first())
        assertEquals(800000,ticks.last())
        assertTrue(ticks.zipWithNext().all{it.first<it.second})
        ticks.forEachIndexed{i,k->assertEquals(i,DeskQuality.toTick(k))}
        assertEquals(200000,ticks[59])
        assertEquals(20000,ticks[24])
    }
    @Test fun accurateEntryAndBounds(){
        for (raw in listOf("0.499","800.001","-2","NaN","1e10","1.2345",""))
            assertNull(DeskQuality.parse(raw,1000,500,800000,1))
        for(n in listOf(500,1000,20001,28075,799999,800000))
            assertEquals(n,DeskQuality.parse(DeskQuality.format(n,1000),1000,500,800000,1))
        assertEquals(12345,DeskQuality.parse("12,345",1000,500,800000,1))
        assertEquals(55,DeskQuality.parse("0.55",100,20,100,5))
        assertNull(DeskQuality.parse("0.54",100,20,100,5))
        assertEquals(-20,DeskQuality.parse("-20",1,-20,20,1))
    }
    @Test fun dynamicHdrModes(){
        fun modes(flags:String)=DeskQuality.hdrModes('1' in flags,'+' in flags,'H' in flags,'D' in flags,'P' in flags,'V' in flags)
        assertTrue(modes("D").isEmpty())
        assertEquals(listOf("1"),modes("1"))
        assertEquals(listOf("1","3","2","4","5"),modes("1+HD"))
        assertEquals(listOf("2","7","5"),modes("HPV"))
        assertEquals(listOf("1","3","2","6","7","4","5"),modes("1HPV"))
        assertEquals(listOf("1","3","4"),modes("1P"))
    }
    @Test fun deskOnlyRoutes(){
        val dir=listOf(File("src/main"),File("app/src/main")).first{it.isDirectory}
        assertFalse(File(dir,"res/xml/preferences.xml").exists())
        val source=File(dir,"java/com/limelight")
        val game=File(source,"Game.kt").readText()
        for(banned in listOf("activeGameMenu", "GameMenu(this,", "afterShow?.invoke"))assertFalse(game.contains(banned))
        for(entry in listOf("DeskPanel.PERFORMANCE","DeskPanel.CROWN","deskControls.open"))assertTrue(game.contains(entry))
        val keys=deskSections.values.flatMap{it.values.flatten()}
        assertEquals(deskParameters.keys,keys.toSet())
        assertEquals(keys.size,keys.distinct().size)
        assertEquals(800000,deskParameters.getValue("seekbar_bitrate_kbps").max)
        assertEquals(50,deskParameters.getValue("seekbar_resolutions_scale").keyStep)
    }
}
