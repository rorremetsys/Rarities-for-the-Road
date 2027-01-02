# Road Movie · Rarities for the Road

Самостоятельный мод для RimWorld 1.7. Версия 0.1.6, автор Korvet. В комплекте 16 машин и мотоциклов, три прицепа, вооружение, запчасти и два восстанавливаемых остова. Основной мод Road Movie для игры не требуется.

В версии 0.1.6 все 12 машин на химтопливе получили повреждаемые баки. При разрушении бака, в том числе от одного удара, машина теряет остаток топлива. Чем его больше, тем выше вероятность взрыва, радиус и урон. Пустой бак не взрывается. У машин из старых сохранений новые узлы могут отсутствовать.

У Predator, «Перуна» и обоих Bullfrog тяговая батарея имеет 80 единиц прочности и вмещает 80 единиц заряда. Батареи не теряют заряд на стоянке и не вызывают топливного взрыва при разрушении. Улучшенная батарея Predator вмещает 160 единиц.

В версии 0.1.5 обновлены спрайты и освещение Werebull, Spikecore, цистерны и фургона. Первый цвет меняет кабину и крылья, второй — броню и отвал. Топливный бак сохраняет бордовый цвет.

В версии 0.1.4 у Хорька и Spikecore обновлены спрайты и освещение. В окне покраски Vehicle Framework выберите первый цвет для кузова и второй для брони. При камуфляже второй цвет участвует и в рисунке кузова. Отдельный тестовый мод FerretVVE больше не нужен.

[Готовый мод](RoadMovieRaritiesForTheRoad) · [Зависимости и описание](RoadMovieRaritiesForTheRoad/About/About.xml) · [Исходники](RoadMovieRaritiesForTheRoad/Source)

## На другом компьютере

1. Склонируйте репозиторий через GitHub Desktop в отдельную папку вне каталога игры. Для разовой установки можно скачать и распаковать ZIP через **Code → Download ZIP**.
2. Скопируйте папку `RoadMovieRaritiesForTheRoad` в `RimWorld/Mods`. Проверьте путь `RimWorld/Mods/RoadMovieRaritiesForTheRoad/About/About.xml`. Все шесть DLL уже собраны.
3. Подключите Harmony, Odyssey, [Vehicle Framework](https://steamcommunity.com/sharedfiles/filedetails/?id=3014915404), [Vanilla Expanded Framework](https://steamcommunity.com/sharedfiles/filedetails/?id=2023507013) и [RimThunder – Core](https://steamcommunity.com/sharedfiles/filedetails/?id=3070495204) с их зависимостями, затем Rarities. Для восстановления «Перуна» и Predator нужен Vanilla Vehicles Expanded. При наличии Combat Extended загрузите его перед RimThunder – Core.

**Для регулярных обновлений на Windows** вместо копирования на шаге 2 один раз создайте ссылку на папку мода. Откройте PowerShell 7 в корне клона и выполните команду ниже. Если Steam установлен в другом месте, добавьте `-GameRoot 'D:\SteamLibrary\steamapps\common\RimWorld'`. Если в Mods уже есть другая папка с таким именем, скрипт остановится.

```powershell
./RoadMovieRaritiesForTheRoad/Install-Local.ps1
```

Закройте игру перед обновлением. На компьютере с изменениями зафиксируйте их в GitHub Desktop и нажмите **Push origin**. На другом компьютере выберите **Fetch origin → Pull origin**. При установке через ссылку повторное копирование не требуется.

## Сборка из исходников

Для сборки используйте Windows, PowerShell 7 на .NET 10 или новее, SDK .NET 10.0.404 либо последующий патч той же серии и локальные файлы RimWorld 1.7 с установленными зависимостями. Версия SDK указана в [global.json](global.json). Выполняйте команды из корня репозитория.

```powershell
# Основная DLL
./RoadMovieRaritiesForTheRoad/Build.ps1

# Ashigaru, BuggyTrailers, VehicleRefits и Quadro
./RoadMovie/Tools/Build-VehicleContent.ps1
```

Чтобы также пересобрать Quadro.CE, укажите путь к Combat Extended 1.7 в последней команде. Пример для стандартной библиотеки Steam в Windows

```powershell
./RoadMovie/Tools/Build-VehicleContent.ps1 -CombatExtendedAssembly 'C:\Program Files (x86)\Steam\steamapps\workshop\content\294100\2890901044\Assemblies\CombatExtended.dll'
```

Оба скрипта принимают `-GameRoot` с путём к папке RimWorld и `-WorkshopRoot` с путём к `steamapps/workshop/content/294100`. Основная DLL попадает в `RoadMovieRaritiesForTheRoad/1.7/Assemblies`, вспомогательные — в [VehicleContent](RoadMovieRaritiesForTheRoad/VehicleContent). Без параметра и переменной окружения `CE_ASSEMBLY` готовая DLL для Combat Extended остаётся без изменений.

## Устройство репозитория

- [RoadMovie.slnx](RoadMovie.slnx) открывает основной проект. В [RoadMovie](RoadMovie) лежат только средства сборки и четыре общих исходника. В [quality/GameCallbacks](quality/GameCallbacks) находится анализатор для SDK.
- [Ashigaru](Ashigaru-Graphics-Editable/Source), [прицепы и переоборудование](Buggy-Trailers-Graphics-Editable/Source) и [Quadro](Quadro-Graphics-Editable/Source) содержат отдельные проекты вспомогательных DLL. Сохранены пути, которые используют файлы проектов.
- Исходные сцены Blender, локальные профили, сохранения, файлы игры и библиотеки сторонних модов в репозиторий не входят. [Лицензия для шейдеров Vehicle Framework](RoadMovieRaritiesForTheRoad/1.7/Shaders/VehicleFramework-LICENSE.txt).
