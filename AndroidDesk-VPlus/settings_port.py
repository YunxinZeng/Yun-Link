"""Compile only the non-visual V+ setting contract. No Preference objects, ordering,
layout, category, icon, fragment, intent or widget XML is exported to AndroidDesk."""
from pathlib import Path
import json
import xml.etree.ElementTree as ET

REMOVED = {'StreamSettings','SettingsPreferenceAdapter','SettingsDetailPreferenceAdapter',
           'SettingsDetailPresentation','SettingsCardStyle','LocalImagePickerPreference',
           'ResetSettingsDialogFragment'}
def contract(file):
    for node in ET.parse(file).iter():
        if len(node):continue
        a={k.split('}')[-1]:v for k,v in node.attrib.items()}
        kind=node.tag.split('.')[-1]
        key=a.get('key') or a['title'].split('/')[-1]
        if kind in ('CheckBoxPreference','SwitchPreferenceCompat','SmallIconCheckboxPreference','ExternalDisplayPreference'):typ='boolean'
        elif kind in ('SeekBarPreference','DecodedFrameQueuePreference'):typ='integer'
        elif 'entries' in a or kind=='DynamicPerfOverlayPositionPreference':typ='enum'
        elif kind=='EditTextPreference':typ='text'
        elif kind=='DisplayChoicePreference':typ='display'
        else:typ='command'
        data={k:a[k] for k in ('title','summary','defaultValue','dependency','min','max','step','keyStep','divisor','text','entries','entryValues','url') if k in a}
        if kind=='DecodedFrameQueuePreference':data.update(min='0',max='5',step='1')
        if typ=='integer':data.setdefault('min','1')
        yield dict(key=key,type=typ,persistent='key' in a and a.get('persistent')!='false',**data)

def generate(v,xml):
    specs=sorted(contract(xml),key=lambda item:item['key'])
    assert len({x['key'] for x in specs})==len(specs)
    lines=[]
    for a in specs:
        def rid(k):
            value=a.get(k,'')
            if value.startswith('@'):return 'R.'+value[1:].replace('/','.')
            return '0'
        def s(k):return json.dumps(a.get(k,''),ensure_ascii=False)
        unit='' if rid('text')!='0' else a.get('text','')
        args=[s('key'),s('type'),rid('title'),rid('summary'),s('defaultValue'),s('dependency'),
              *[a.get(k,'1') for k in ('min','max','step','divisor')],rid('entries'),rid('entryValues'),
              rid('text'),json.dumps(unit),str(a['persistent']).lower(),s('url'),a.get('keyStep','0')]
        lines.append('    DeskParam('+', '.join(args)+')')
    (v/'DeskContract.kt').write_text('// GPL-3.0-only | Extracted non-visual parameter schema from V+ 94bcac94\npackage com.limelight\ninternal val deskParameters = listOf(\n'+',\n'.join(lines)+'\n).associateBy { it.key }\n','utf8')

def adapt(v,patch):
    main=v.parents[2]
    q=v/'preferences'
    # Keep the upstream XML only as a JVM test fixture.
    source=main/'res/xml/preferences.xml'
    generate(v,source)
    fixture=main.parent/'test/fixtures/preferences.xml'
    fixture.parent.mkdir(parents=True,exist_ok=True)
    source.rename(fixture)
    for test in (main.parent/'test').rglob('*.kt'):
        s=test.read_text('utf8')
        if 'xml/preferences.xml' in s:
            s=s.replace('File(resourceDir, "xml/preferences.xml")','File(resourceDir, "../../test/fixtures/preferences.xml")')
            s=s.replace('File(main, "res/xml/preferences.xml")','File(main, "../test/fixtures/preferences.xml")')
            test.write_text(s,'utf8')
    for name in REMOVED:assert not (q/(name+'.kt')).exists()
    f=q/'SettingsResetManager.kt'
    text=f.read_text('utf8')
    start=text.index('    internal fun resourcePreferenceKeys')
    end=text.index('\n    }',start)+6
    patch(f,(text[start:end],'''    internal fun resourcePreferenceKeys(context: Context): Set<String> =
        com.limelight.deskParameters.values.filter { it.persistent }.mapTo(mutableSetOf()) { it.key }'''))
    patch(v/'utils/UpdateManager.kt',
          ('if (updateInfo.downloadUrls.isNotEmpty()) {','if (!context.packageName.startsWith("dev.androiddesk.") && updateInfo.downloadUrls.isNotEmpty()) {'),
          ('return packageInfo.versionName ?: "0.0.0"','return if (context.packageName.startsWith("dev.androiddesk.")) "12.18.11" else packageInfo.versionName ?: "0.0.0"'),
          ('version.text = "v$curVer → v','version.text = "Moonlight V+  v$curVer → v'))
    from session_port import adapt_session
    adapt_session(v,patch)
