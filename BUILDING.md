# Сборка WitchWare для Windows x64

Для обычной установки игры достаточно [одного EXE](README.md). Этот раздел предназначен для разработки и проверки состава выпуска.

## Что лежит в репозитории

- `OrbTools` — исходники интерфейса, установки, сети, Rich Presence, обслуживания и проверок. В `kit-files.txt` перечислены файлы базового проекта, которые разрешено упаковать.
- За отображение этапов отвечает [InstallProgress.cs](OrbTools/InstallProgress.cs). [Resume.cs](OrbTools/Resume.cs) хранит путь к выбранному NUP с защитой текущей учётной записи Windows. [Recovery.cs](OrbTools/Recovery.cs) проверяет Python из комплекта, а [maintenance.py](OrbTools/maintenance.py) проверяет файлы по манифесту и сохраняет заменяемые версии.
- [ModDesk.cs](OrbTools/ModDesk.cs) и [mods.py](OrbTools/mods.py) управляют локальными модами. [SaveDesk.cs](OrbTools/SaveDesk.cs) показывает резервные копии. [Uninstall.cs](OrbTools/Uninstall.cs) и [uninstall.py](OrbTools/uninstall.py) обрабатывают удаление и возврат данных. [nup_choice.py](OrbTools/nup_choice.py) проверяет отдельно выбранный NUP.
- [WitchPresence.cs](OrbTools/WitchPresence.cs) выбирает статус и добавляет прогресс. Тексты хранятся в [presence.py](OrbTools/presence.py), а [DiscordRpc.cs](OrbTools/DiscordRpc.cs) передаёт их клиенту Discord.
- [GameLocations.cs](OrbTools/GameLocations.cs) хранит пути к играм в профиле Windows. [DesktopShortcut.cs](OrbTools/DesktopShortcut.cs) создаёт ярлык, [relocate.py](OrbTools/relocate.py) проверяет перенос и обновляет ссылки внутри установки.
- [SelfUpdate.cs](OrbTools/SelfUpdate.cs) отвечает за замену EXE, перезапуск, возврат предыдущей версии при раннем сбое и очистку временных файлов после открытия окна.
- [ReleaseDesk.cs](OrbTools/ReleaseDesk.cs) проверяет выпуски и загруженные файлы. [Adventures.cs](OrbTools/Adventures.cs) ведёт локальную историю, [AtelierInput.cs](OrbTools/AtelierInput.cs) обрабатывает ввод, [Atmosphere.cs](OrbTools/Atmosphere.cs) и [WitchPixels.cs](OrbTools/WitchPixels.cs) отвечают за оформление ателье.
- `Liftoff-Dev` — исходный код на основе [OrbitalsPCRecomp, ревизия 14ef48e](https://github.com/Dimi-Sama/OrbitalsPCRecomp/tree/14ef48e6addbe94bae40d94cbd8b6317398f0689) с изменениями для WitchWare. Из исходного комплекта исключены галерея снимков, содержащий её README и настройки GitHub исходного проекта.
- `restore.py` — получение проверенных двоичных зависимостей из соответствующего выпуска. Исходный код декодера, сценарии сборки среды выполнения и тексты лицензий уже в дереве исходников.
- `SHA256SUMS.txt` — хеш готового EXE для этого тега. Повторная сборка может отличаться по хешу из-за времени сборки и метаданных компилятора.

## Автономный комплект

В EXE входят 25 компонентов сборки. Их версии и контрольные суммы зафиксированы в исходниках. Установщик сверяет локальный кэш и берёт недостающие файлы из комплекта. Два наиболее крупных пакета хранятся со сжатием XZ. За чтение GCC отвечает [get_deps.py](Liftoff-Dev/tool/get_deps.py), за проверку и восстановление Zig — [fetch_zig.py](Liftoff-Dev/tools/linux-cross/fetch_zig.py). Перечень компонентов и источников приведён в [уведомлениях](OrbTools/redist/NOTICE.txt).

## Активация

Проверка ключа выполняется офлайн. В исходниках и EXE хранятся только контрольные значения для проверки случайных ключей. Защищённая запись активации привязана к профилю Windows. Активация в интерфейсе не ограничивает доступ к публичным вложениям или исходникам. Ключи пользователей не являются частью сборки.

## Сборка лаунчера

Нужны Windows x64, CPython 3.14 x64 и компилятор C# из .NET Framework 4.x. Распакуйте исходники в отдельную папку с коротким путём. Закройте запущенный лаунчер. Скачайте [Witchware.exe для beta.14](https://github.com/hexelune/witchware-downloads/releases/download/v0.1.0-beta.14/Witchware.exe) в другую папку.

Из корня исходников в PowerShell выполните

```powershell
py -3.14 -B restore.py D:\Downloads\Witchware.exe
py -3.14 -B OrbTools\build.py
```

Первая команда проверяет SHA-256, читает встроенный архив без запуска EXE и извлекает только зависимости и универсальную среду выполнения. Локальные изменения она не затирает. Вторая пересобирает интерфейс и создаёт `Hex3lune's Witchware.exe`. В выпуске этот файл переименован в `Witchware.exe`. Не запускайте установку игры в рабочей папке Git.

## Сборка среды выполнения и проверки

Полный исходный код среды выполнения находится в `Liftoff-Dev/runtime`. Для самостоятельной сборки нужны инструменты из [инструкции базового проекта](Liftoff-Dev/BUILDING.md) и расположение MinGW, SDL3 и инструментов Vulkan, ожидаемое [build_qhd.py](OrbTools/build_qhd.py). В уже подготовленной локальной установке WitchWare инструменты доступны после сборки. Из корня такой установки запустите

```powershell
.\Liftoff-Dev\python\python.exe -B OrbTools\build_qhd.py --jobs 7
```

Итоговый файл `Liftoff-Dev\build\qhd-pads\runtime_win64_win32.exe` можно скопировать в `Liftoff-Dev\bin` в дереве исходников **после** восстановления зависимостей, затем повторить сборку лаунчера. Подробности и вариант с профильной оптимизацией — в [инструкции](OrbTools/README-RU.txt).

Проверки без данных игры в корне подготовленного дерева

```powershell
py -3.14 -I -B -X utf8 OrbTools\check.py
py -3.14 -I -B -X utf8 OrbTools\test_pair.py channel
py -3.14 -I -B -X utf8 OrbTools\presence.py --self-test
```

`check.py` и `test_pair.py` проверяют локальную сеть и WebRTC между процессами на одном ПК. Доступность прямого маршрута между разными провайдерами они не проверяют.

Не добавляйте в Git локальные копии игры, модули после компиляции игры, логи, сетевые реквизиты, ключи, прошивку или сохранения. Для распространения используйте отдельное дерево исходников и проверенный EXE. Сохраняйте [NOTICE.txt](Liftoff-Dev/NOTICE.txt), лицензии, авторство и исходную заставку SwitchRECOMP.

**SwitchRecomp by MZ Labs** · [GNU AGPL v3](LICENSE.txt) · [Компоненты комплекта](OrbTools/redist/NOTICE.txt)

## Отдельное обновление данных прогрева

В приватной среде разработки запустите команду из каталога исходников. Выберите существующую выходную папку и локальную таблицу, полученную при прохождении на той же версии игры.

~~~powershell
python -I -B -X utf8 OrbTools/effects.py pack --version 1 --out .\output .\pipelines.tsv
~~~

Каждый номер содержит все дополнения к одной встроенной таблице. Проверяются версия, контрольные суммы, поля и наличие подходящих шейдеров на ПК. При несовпадении остаётся встроенный список. Модуль не содержит исполняемого кода. Перед выдачей новой версии проверьте происхождение добавленных строк и воспроизведите их в изолированном тесте. Исполняемые компоненты доставляются с лаунчером.
