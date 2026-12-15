"""Six local co-op checkpoints, one private session per scene. No system input."""
import argparse
import csv
import hashlib
import json
from pathlib import Path
import re
import shutil
import statistics
import sys
import time

sys.path.insert(0,str(Path(__file__).resolve().parent))
import bridge
import fps
import test_pair as test
from launcher import core
from launcher.tasks import Stopped

BASE=bridge.KIT / 'build' / 'level-test'
NAMES=dict(Music='Пещеры у ядра астероида',Gravity='Гравитация',Asteroids='Поле астероидов',
           Colour='Цвет', Garden='Тайный сад', Pump='Ледяные глубины')
CHECKPOINTS=('CheckPoint_MusicHulk','GravityHulk_Entrance','AsteroidFields - FirstArrival',
             'ColourHulk_Entrance','SecretGarden_Entrance','PumpHulk_Entrance')
FILES=('AutoSave','ProfileSave','SharedGameSettings','OrbInputUserSettings')
MOTION=['1200:20000000000/1600,6800:40000000000/700,12800:20000000000/1700,19600:10000000000/600,26000:20000000000/950',
        '2200:20000000000/2250,7800:10000000000/550,13900:20000000000/1000,20400:40000000000/650,25500:20000000000/1300']
START=['200:1,1700:1,3200:1,4700:1,6200:1,7700:1,9200:1,10700:1,12200:1,13700:1,15200:1,16700:1,18200:1,19700:1,21200:1,24500:10000000000/500,25600:1,27300:10000000000/500,28500:1',
       '660:1,2160:1,3660:1,5160:1,6660:1,8160:1,9660:1,11160:1,12660:1,14160:1,15660:1,17160:1,18660:1,20160:1,21660:1,24500:40000000000/500,25600:1,27300:40000000000/500,28500:1']

def source(key):
    folder=BASE/'profiles'/key/'user'
    if folder.resolve()!=folder or key not in NAMES:
        raise ValueError('Ожидался каталог локального теста')
    check=CHECKPOINTS[list(NAMES).index(key)].encode('ascii')+b'\0'
    for f in FILES:
        path=folder/f
        if not path.is_file() or path.resolve()!=path or path.stat().st_size>1048576:
            raise ValueError('Нет корректной копии сохранения для участка «'+NAMES[key]+'».')
        obj=path.read_bytes()
        if not obj.startswith(b'GVAS') or (f in FILES[:2] and check not in obj):
            raise ValueError('Контрольная точка не совпадает. Участок «'+NAMES[key]+'».')
    return folder

def validate_run(log, ts, key, expected):
    # frames.csv begins later than the log. Match their clocks via frame numbers.
    markers = re.findall(r'\[\s*([\d.]+)\] \[nvn\] frame pacing up to frame (\d+):', log)
    offsets = [float(t)-ts[int(n)-1]/1e6 for t,n in markers if 0<int(n)<=len(ts) and 70<float(t)<150]
    if not offsets:
        raise ValueError('Недостаточно данных для сверки времени кадров.')
    offset = statistics.median(offsets)
    geometry = re.findall(r'\[\s*([\d.]+)\] \[vk\] present geometry: source (\d+x\d+), viewport (\d+x\d+), window (\d+x\d+)', log)
    initial = [g[1:] for g in geometry if float(g[0])-offset <= 84]
    if not initial or initial[-1][0]!=expected or any(g[1:]!=initial[-1] for g in geometry if 84<float(g[0])-offset<=144):
        raise ValueError('Не удалось подтвердить постоянное разрешение. Не меняйте размер окна во время замера.')
    step = 4 if key=='Asteroids' else 3
    motion = re.search(r"\[\s*([\d.]+)\] input script file: step "+str(step)+r" 'step-\d+'", log)
    if not motion or abs(float(motion[1])-offset-114)>1:
        raise ValueError('Не подтверждено начало движения двух игроков.')
    events = re.findall(r'\[\s*([\d.]+)\] input test: \d+ ms P1 (\w+) x-?\d+ P2 (\w+) x-?\d+', log[motion.end():])
    for player in (1,2):
        if not any(e[player]!='0' and float(e[0])-offset<144 for e in events):
            raise ValueError('В журнале нет движения игрока '+str(player)+'.')
    return offset, initial[-1]

class Scene:
    def __init__(self,key,profile,task):
        self.key=key
        self.task=task
        self.runtime=bridge.GAME/'Orbitals.exe'
        self.cache=bridge.local_pipeline_cache(bridge.GAME)
        self.settings=bridge.renderer_options(profile, 'auto', True)
        self.events=[(28, START)]
        if key=='Asteroids':
            self.events.append((74.3, ['0:2/4500']*2))
        self.events.extend([(78,'before'),(84,'idle'),(114,MOTION),(147,'after')])
        self.done=False
        self.next_read=0
        self.origin=None
        self.pictures={}

    def copy_saves(self,saves,folder):
        self.folder=folder
        self.run=folder/'solo'
        src=source(self.key)
        out=saves/'user'
        out.mkdir()
        if out.resolve()!=out or not out.is_relative_to(folder):
            raise ValueError('Нужна отдельная папка прогресса')
        for f in FILES:
            shutil.copyfile(src/f,out/f)

    def tick(self,folder):
        self.task.check()
        if self.folder!=folder:
            raise RuntimeError('Смена тестовой папки')
        now=time.monotonic()
        if self.origin is None:
            if now<self.next_read:return
            self.next_read=now+.04
            try:
                with (self.run/'frames.csv').open('rb') as f:
                    f.seek(max(0,(self.run/'frames.csv').stat().st_size-384))
                    t=float(f.read().split(b'\n')[-2].split(b',')[0])/1000
            except (OSError,ValueError,IndexError):
                return
            if t>=80:self.origin=now-t
        else:
            t=now-self.origin
        if not self.events or t<self.events[0][0]:
            return
        target,event=self.events.pop(0)
        if isinstance(event,list):
            if event is MOTION:bridge.emit('Движение двух игроков · 30 с')
            lines=[test.sequence(x) for x in event]
            test.write(self.run/'pad.txt',f"step-{time.time_ns()}\n{lines[0]}\n{lines[1]}\n")
        elif event=='idle':
            bridge.emit('Без движения · 30 с')
        else:
            test.capture(folder,wait=True)
            pic=test.latest(self.run)
            if not pic or pic in self.pictures.values() or not test.png_complete(pic):
                raise ValueError('Не получен кадр тестовой сцены')
            self.pictures[event]=pic
            self.done=event=='after'

    def result(self):
        if not self.done:
            raise ValueError('Окно закрыто до окончания теста')
        with (self.run/'frames.csv').open(encoding='utf-8-sig',newline='') as f:
            ts=fps.timestamps(f)
        log=(self.run/'Orbitals.log').read_text('utf8','replace')
        if not ts or ts[-1]<144000000 or 'minimized, presents dropped' in log:
            raise ValueError('Данные неполные. Не сворачивайте тестовое окно.')
        expected='1920x1080' if self.settings['SWR_PC_PROFILE']=='light' else '2560x1440'
        offset,geo=validate_run(log,ts,self.key,expected)
        # A menu may also run at 60. Reject runs without substantial gameplay.
        samples=[float(n) for t,n in re.findall(r'^\[\s*([\d.]+)\] \[vk\] replay up to frame \d+, per frame: ([\d.]+) draws',log,re.M) if 88<float(t)-offset<143]
        if len(samples)<8 or sum(n>=550 for n in samples)<.8*len(samples):
            raise ValueError('Тест не дошёл до игрового участка. Проверьте снимки в '+str(self.run))
        out=dict(level=self.key,profile=self.settings['SWR_PC_PROFILE'],resolution=expected,
                 viewport=geo[1],window=geo[2],folder=str(self.run),images={k:v.name for k,v in self.pictures.items()})
        for label,start in (('idle',84),('motion',114)):
            out[label]=fps.measure(ts,start,start+30)
        return out

def run(profile,task,levels=None):
    levels=levels or list(NAMES)
    for k in levels:source(k)
    group=BASE/'results'/(time.strftime('%Y%m%d-%H%M%S')+'-'+profile)
    if group.resolve()!=group:raise ValueError('Тестовая папка не должна быть ссылкой.')
    group.mkdir(parents=True)
    test.BASE=group/'sessions'
    data=dict(profile=profile,sha256=hashlib.sha256((bridge.GAME/'Orbitals.exe').read_bytes()).hexdigest(),scenes=[])
    bridge.emit('Снимки и замеры сохраняются в '+str(group))
    summary=group/'results.csv'
    with summary.open('x',encoding='utf-8-sig',newline='') as f:
        writer=csv.writer(f,delimiter=';')
        writer.writerow(['Участок','Разрешение','Без движения, FPS','В движении, FPS','1% low в движении','Худшая секунда','Максимум, мс','Интервалов от 50 мс'])
        for i,k in enumerate(levels,1):
            task.check()
            bridge.emit(f'@scene {i} {len(levels)} {NAMES[k]}')
            scene=Scene(k,profile,task)
            if test.run_pair(260,0,solo=True,height=1440,benchmark=scene):
                raise ValueError('Ошибка в тесте «'+NAMES[k]+'». Проверьте журнал сессии.')
            task.check()
            rec=scene.result()
            data['scenes'].append(rec)
            (group/'results.json').write_text(json.dumps(data,ensure_ascii=False,indent=2),encoding='utf8')
            a,m=rec['idle'],rec['motion']
            low=min(x['worst_1s_fps'] for x in (a,m))
            writer.writerow([NAMES[k],rec['resolution'],a['average_fps'],m['average_fps'],m['low_1pct_fps'],low,
                             max(x['max_ms'] for x in (a,m)),sum(x['at_least_50ms'] for x in (a,m))])
            f.flush()
            bridge.emit(f"{NAMES[k]} · покой {a['average_fps']:.1f} · движение {m['average_fps']:.1f} · худшая секунда {low} FPS")
    bridge.emit('Проверено участков '+str(len(levels))+'. Отчёт в '+str(summary))

if __name__=='__main__':
    ap=argparse.ArgumentParser()
    ap.add_argument('--profile',choices=('smooth','light'),default='smooth')
    args=ap.parse_args()
    bridge.init()
    try:
        with core.instance_lock(bridge.KIT/'build/orbitals-pc'):
            run(args.profile,bridge.cancellable())
    except Stopped:
        print('Автотест остановлен. Готовые замеры сохранены.')
        sys.exit(2)
    except (OSError,ValueError,RuntimeError,core.LauncherError) as e:
        print('Автотест прерван. '+str(e))
        sys.exit(1)
