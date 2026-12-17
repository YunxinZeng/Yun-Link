"""Cross-check Link 5.4's on-device recovery traces. Does not grant acceptance."""
from datetime import datetime
import json
from pathlib import Path
import re
import sys


def require(value, message):
    if not value:
        raise ValueError(message)


def check(folder):
    def text(name):
        return (folder / name).read_text('utf-8-sig')

    def load(name):
        return json.loads(text(name + '.json'))

    build = load('build')['products']
    require(build['app-nonRoot-debug.apk'] in text('tablet.txt'), 'different APK')
    active, stopped, after, cold = map(load, ['sample54', 'idle54', 'after54', 'cold'])
    require(active['pid'] == stopped['pid'] == after['pid'] != cold['pid'], 'wrong process')
    require(cold['host'] == build['AndroidDesk.Host.dll'], 'different host')
    for sample in (active, stopped, after, cold):
        require(build['安卓设备管理面板.exe'] == sample['exe'], 'different EXE')
        require(set(sample['tcp']) == {48984, 48989, 49010}, 'listener unavailable')
    require({'AndroidDesk.Host.dll', 'dxgi.dll', 'nvEncodeAPI64.dll', 'AUDIOSES.DLL'}
            <= set(active['modules']), 'runtime modules')
    require(set(active['udp']) == {48998, 48999, 49000}, 'media sockets')
    require(not any(s['udp'] for s in (stopped, after, cold)), 'media sockets after stop')
    require('ENet peer acknowledged disconnection' in text('stop.txt'), 'Android stop')
    require('click t=' in text('recheck54.events'), 'missing click receipt')
    require('Connection terminated: 0' in text('second54.txt'), 'Windows stop')
    mounts = text('mount-link54.txt')
    for route in ('wifi', 'folder'):
        require(re.search(rf'^{route} Z: .*verified=True protected=True', mounts, re.M)
                and f'{route} WPF unmounted Z: verified' in mounts, route + ' drive verification')
    previous = datetime.fromisoformat(active['at'])
    for index, (host, client) in enumerate([('host.jsonl', 'client.txt'), ('reconnect.jsonl', 'second54.txt')]):
        rows = [json.loads(line) for line in text(host).splitlines()]
        log = text(client)
        first, last = [datetime.fromisoformat(r['at']) for r in (rows[0], rows[-1])]
        if index == 0:
            require(first <= previous < last < datetime.fromisoformat(stopped['at']), 'first interval')
            require('RTSP ANNOUNCE request failed: 403' in log and
                    log.index('failed: 403') < log.index('Starting video stream'), 'permission sequence')
        else:
            require(datetime.fromisoformat(stopped['at']) < first < last < datetime.fromisoformat(after['at']),
                    'reconnect interval')
        require('JNI 3440x1440 fps=165 kbps=85000' in log and 'decoder=3440×1440' in log
                and 'view=2560×1071' in log, 'client negotiation')
        for row in rows:
            m = row['metrics']
            require((m['width'], m['height'], m['fps'], m['kbps'], m['format'], m['encrypted']) ==
                    (3440, 1440, 165, 85000, 2, True), 'server negotiation')
            require(row['media']['running'] and not row['media']['fault'], 'inactive sample')
        start, end = rows[0]['media'], rows[-1]['media']
        require(end['auth'] and end['play'] and end['elapsed'] > 5000 and
                end['sent'] > start['sent'] and end['signal'] > 0 and end['inputs'] > start['inputs'],
                'host counters')
        frames = [int(v) for v in re.findall(r'DeskScreen: frames=(\d+)', log)]
        audio = [(int(s), int(h)) for s, h in re.findall(r'signalBlocks=(\d+) head=(\d+)', log)]
        require(len(frames) > 3 and frames[-1] > frames[0] and audio[-1][0] > 0
                and audio[-1][1] > audio[0][1], 'client counters')
        print(host, 'last active sample ms', end['elapsed'], 'sent', end['sent'], 'render callbacks',
              frames[-1], 'signal blocks', audio[-1][0], 'audio head', audio[-1][1])
    print('Observed recovery, two streaming intervals and two mapped drives. No full acceptance.')


if __name__ == '__main__':
    check(Path(sys.argv[1]))
