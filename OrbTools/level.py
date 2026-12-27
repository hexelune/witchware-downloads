"""Launch one isolated local checkpoint with physical controllers."""
from pathlib import Path
from types import SimpleNamespace
import argparse
import os
import shutil
import subprocess
import sys
import tempfile

sys.path.insert(0,str(Path(__file__).resolve().parent))
import bridge
import test_pair
import six_levels as six
from launcher import core
HERE = six.BASE
KIT = bridge.KIT
NAMES = six.NAMES
FILES = six.FILES


def prepare(key, buttons='auto', flicker=False, profile='smooth'):
    source = six.source(key)
    game = core.installation(bridge.GAME)
    core.require_supported_game(game.ids)
    env = os.environ.copy()
    env.update(bridge.renderer_options(profile, buttons, flicker))
    tools = test_pair.shader_env(bridge.launch, game, env)
    area = HERE / 'runs'
    area.mkdir(exist_ok=True)
    if area.resolve() != area:
        raise ValueError('Ожидался отдельный каталог для тестов')
    folder = Path(tempfile.mkdtemp(prefix=key+'-', dir=area))
    saves = folder / 'saves'
    user = saves / 'user'
    user.mkdir(parents=True)
    for name in FILES:
        shutil.copyfile(source / name, user / name)
        if (user / name).samefile(source / name):
            raise ValueError('Требуется независимая копия прогресса')
    run = core.session_directory(game, SimpleNamespace(saves=saves), run=folder / 'solo',
                                 runtime_override=game.exe)
    if (run / core.DATA / "save").resolve() != saves.resolve():
        raise ValueError('Папка сохранений не изолирована')
    if (game.root / 'pad_art').is_dir():
        core.link_directory(run / 'pad_art', (game.root / 'pad_art').resolve())
    if bridge.launch.check_shader_layout(run, env).resolve() != tools:
        raise ValueError('Не найдены шейдеры')
    # Keep display, audio and input choices independent for this launch.
    shutil.copyfile(game.root / 'Orbitals.ini', run / 'Orbitals.ini')
    # F10 stores audio, VSync, counter and input preferences separately.
    # Start with those same choices but keep any in-test edits local.
    pc_settings = game.root / 'orbitals-pc-settings.ini'
    if pc_settings.is_file():
        shutil.copyfile(pc_settings, run / pc_settings.name)
    cache = bridge.local_pipeline_cache(game.root) or HERE / 'vk'
    cache.mkdir(exist_ok=True)
    env['NXRT_VK_CACHE_DIR'] = str(cache)
    print('Тестовое сохранение', user, flush=True)
    return test_pair.launch_args('solo', run, 0), env

def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('level', nargs='?', choices=tuple(NAMES))
    parser.add_argument('--check', action='store_true')
    parser.add_argument('--buttons', choices=('auto','xbox','nintendo','playstation','keyboard'), default='auto')
    parser.add_argument('--flicker', action='store_true')
    parser.add_argument('--presence', action='store_true')
    parser.add_argument('--profile', choices=('smooth','light'), default='smooth')
    args = parser.parse_args()
    bridge.init()
    key = args.level
    if not key:
        print('Orbitals   /   Проверка уровней   /   Локальная игра')
        print('Каждый запуск создаёт новую копию. Основной прогресс сохраняется отдельно.')
        print('Сюжетные флаги взяты из пещер. Некоторые головоломки могут быть уже решены или недоступны.')
        for i, (k, name) in enumerate(NAMES.items(), 1):
            print(f'  {i}.  {name}  ({k})')
        pick = input('Введите номер или нажмите Enter для выхода > ').strip()
        if not pick:
            return 0
        if pick not in [str(i) for i in range(1,len(NAMES)+1)]:
            raise ValueError('Нет такого номера')
        key = tuple(NAMES)[int(pick)-1]
    command, env = prepare(key,args.buttons,args.flicker,args.profile)
    if args.check:
        return 0
    print('Выберите локальную игру, подключите обоих игроков и нажмите «Продолжить».', flush=True)
    import game_status
    with game_status.observe(Path(command[-1]).parent, 'offline', args.presence, bridge.emit, env):
        return subprocess.call(command, env=env, cwd=KIT)

if __name__ == '__main__':
    raise SystemExit(main())
