"""Check AndroidDesk Link 5.2 field measurements. Never assigns acceptance status."""
import json
import re
import sys
from pathlib import Path


def check(condition, message):
    if not condition:
        raise ValueError(message)


def audit(folder):
    def read(name):
        return (folder/name).read_text('utf-8-sig')

    def obj(name):
        return json.loads(read(name+'.json'))

    product = obj('build')['products']
    check(read('identity53.txt').split(' -> ')[1].split()[0] == product['app-nonRoot-debug.apk'], 'tablet build')
    active = obj('active53')
    check(active['exe'].lower() == product['安卓设备管理面板.exe'], 'desktop build')
    check({'AndroidDesk.Host.dll', 'dxgi.dll', 'nvEncodeAPI64.dll', 'AUDIOSES.DLL'} <= set(active['modules']), 'modules')
    check(set(active['udp']) == {48998, 48999, 49000}, 'media sockets')
    for label in ('idle53', 'afterfast', 'shut53', 'retired'):
        data = obj(label)
        check(data['pid'] == active['pid'] and not data['udp'], label)
        expected = set() if label in ('shut53', 'retired') else {48984, 48989, 49010}
        check(set(data['tcp']) == expected, label+' listener')

    sessions = []
    for line in read('host.jsonl').splitlines():
        record = json.loads(line)
        m = record['media']
        check(m['running'] and not m['fault'], 'unexpected session state')
        # PLAY may precede the authenticated ENet packet. No capture/input before both gates.
        if not (m['auth'] and m['play']):
            check(not any(m[k] for k in ('frames','sent','bytes','opus','inputs','signal','pings')),
                  'media started before authentication')
        if not sessions or m['elapsed'] < sessions[-1][-1]['media']['elapsed']:
            sessions.append([])
        sessions[-1].append(record)

    # logcat dumps overlap. Deduplicate complete records, maintaining their device timestamps.
    logs = sorted(set(line for name in ('stop53','hevc53','avc53','full53','endfast')
                      for line in read(name+'.txt').splitlines() if line))
    starts = [i for i,line in enumerate(logs) if 'DeskVideo: request=' in line]
    blocks = ['\n'.join(logs[i:j]) for i,j in zip(starts,starts[1:]+[len(logs)])]
    check(len(blocks) == 6 and 'ANNOUNCE request failed: 403' in blocks[1] and
          'DeskScreen:' not in blocks[1] and 'Starting video stream' not in blocks[1], 'reused grant')
    blocks.pop(1)
    cases = ['focus53', 'hevc53', 'avc53', 'fec10', 'rapid']
    check(len(sessions) == len(blocks) == len(cases), 'different numbers of sessions')
    result = []
    for i, (host, client, case) in enumerate(zip(sessions, blocks, cases)):
        m = host[-1]['media']
        q = host[-1]['metrics']
        codec = ('avc', 'hevc', 'av1')[q['format']]
        check(all(row['metrics'] == q for row in host), 'request changed during '+case)
        check(q['encrypted'] and q['step']=='ANNOUNCE' and
              (q['width'], q['height'], q['fps'], q['kbps'])==(3440, 1440, 165, 85000), case+' parameters')
        check('JNI 3440x1440 fps=165 kbps=85000' in client and 'view=2560×1071' in client and
              'decoder=3440×1440' in client and 'c2.qti.'+codec+'.decoder' in client, case+' decoder')
        check((q['fec'],q['budget']) == ((10,76352) if case=='fec10' else (20,69990)),case+' FEC')
        check(('fec=10' if case=='fec10' else 'fec=-2') in client,case+' FEC request')
        check(m['auth'] and m['play'] and m['pings']>=2 and m['sent']>100 and m['opus']>100 and m['inputs']>0 and
              m['signal']>0 and 'click t=' in read(case+'.events'), case+' media/input')
        if i:
            check('Connection terminated: 0' in client,case+' host stop')
        frames = [tuple(map(int,s)) for s in re.findall(r'DeskScreen: frames=(\d+) outputs=(\d+) clock=(\d+)',client)]
        sounds = [tuple(map(int,s)) for s in re.findall(r'DeskSound: samples=(\d+) signalBlocks=(\d+) head=(\d+) hz=48000 ch=2',client)]
        for series in (frames,sounds):
            check(len(series)>2 and all(b>a for a,b in zip(series[0],series[-1])),case+' decoder/audio counters')
        metrics = re.findall(r'(\d+) 个采样窗口.*?接收 ([\d.]+) fps.*?渲染 ([\d.]+) fps 解码 ([\d.]+) ms.*?网络丢帧 ([\d.]+)%',client)
        check(bool(metrics),case+' measurement')
        windows, rx, render, decode, loss = metrics[-1]
        result.append(dict(case=case,codec=codec,fec=q['fec'],budgetKbps=q['budget'],lastHostPoll=m,
                           averageEncodedMbps=round(8*m['bytes']/m['elapsed']/1000,3),
                           lastDecoderOutputs=frames[-1][1],lastPresentationCallbacks=frames[-1][0],
                           lastAudioHead=sounds[-1][2],nonSilentBlocks=sounds[-1][1],windows=int(windows),
                           receivedFps=float(rx),renderFps=float(render),decodeMs=float(decode),lossPercent=float(loss)))
    return result


if __name__ == '__main__':
    print(json.dumps(audit(Path(sys.argv[1])), ensure_ascii=False, indent=2))

