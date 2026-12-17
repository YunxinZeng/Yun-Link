"""Route app-facing intents to the product. Never build a launcher from the source vendor."""
from pathlib import Path
import re
def apply_boundary(dst,v):
    for path in (dst/'app/src').rglob('*.kt'):
        text=path.read_text('utf8')
        if path.name=='LauncherManifestTest.kt':
            if text.count('"PcView"')!=5:raise RuntimeError("Launcher test drift")
            new=text.replace('pcViewIsTheOnlyLauncher','deskHomeIsTheOnlyLauncher').replace('"PcView"','"DeskHome"')
            new=new.replace('        for (category in listOf(','''        assertTrue(components.none { it.component() in setOf("PcView", "AppView") })
        assertEquals(".DeskApplication",application.android("name"))
        for (category in listOf(''')
        else:
            new=text.replace('PcView::class.java','DeskHome::class.java').replace('AppView::class.java','DeskHosts::class.java')
            new=new.replace('PcView.ComputerObject','DeskLibrary.ComputerObject')
            new=re.sub(r'\bAppView\.(?=AppObject|[A-Z_]+_EXTRA)','DeskLibrary.',new)
            new=re.sub(r'import com.limelight\.(?:PcView|AppView)\n','import com.limelight.'+('DeskHome' if path.name=='ShortcutHelper.kt' else 'DeskLibrary')+'\n',new)
        if path.name=='DynamicTimeoutManager.kt':
            source='addressStats.computeIfAbsent(address) { ConnectionStats() }'
            assert new.count(source)==2
            new=new.replace(source,'addressStats.getOrPut(address) { ConnectionStats() }')
        if new!=text:path.write_text(new,'utf8',newline='\n')
    for name in ('PcView.kt','AppView.kt','LimelightApplication.kt'):
        assert not (v/name).exists(),name
    manifest=(dst/'app/src/main/AndroidManifest.xml').read_text('utf8')
    assert all(key in manifest for key in ['.DeskHome','.DeskApplication','.DeskHosts','@drawable/desk_logo'])
    assert not re.search('android:(?:name|targetActivity)="[.](?:PcView|AppView)"',manifest)

