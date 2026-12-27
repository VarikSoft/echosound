# Интерфейс EchoSound

[Короткий обзор интерфейса без скримера](readme/interface.mp4) показывает [главное меню](readme/main-menu.png), [магазин](readme/supplies.jpg), [примерочную](readme/locker.png), [выбор глубины](readme/lift-map.png) и спуск. В записи используются тестовые кредиты и две локальные модели водолазов.

В доке верхняя строка показывает число занятых мест и баланс. На панели лифта выбранный сектор отмечается галочкой в списке и подсветкой на схеме. Над схемой указана глубина. Бирюзовый цвет выделяет показания приборов, янтарный — основное действие.

На уровне график шума реагирует на шаги, бег, прыжки, приземление и голос своего водолаза. Сигналы других игроков, приманки и отражения в график не попадают. Цвет волны берётся из костюма. Состояния QUIET, ACTIVE и LOUD задаются в [PlayerStatsHUD.cs](../Assets/EchoSound/Scripts/UI/PlayerStatsHUD.cs).

## Как изменить экран в Unity

В окне Project откройте двойным щелчком нужный файл в [Assets/EchoSound/UI](../Assets/EchoSound/UI). В UI Builder выберите элемент в Hierarchy. Текст меняется в Inspector → Attributes, отступы, размеры, иконки и шрифты — в Inspector → Inlined Styles. Для общей правки выберите класс в панели StyleSheets. Сохраните изменения через Ctrl+S.

Для предпросмотра удобно задать холст 1600 × 900 и тему Unity Default Runtime Theme. Масштаб в игре задаёт [EchoSound.asset](../Assets/EchoSound/UI/EchoSound.asset). В режиме Expand на экране остаётся как минимум 1440 × 900 единиц. У широких экранов появляется место по бокам, у узких — сверху и снизу.

| Что редактировать | Файл |
| --- | --- |
| Главное меню, логотип, фон, загрузка | [MainMenu.uxml](../Assets/EchoSound/UI/MainMenu.uxml) |
| Этажи бункера, подписи, опасность и глубина | [BunkerMap.uxml](../Assets/EchoSound/UI/BunkerMap.uxml) |
| Карта, легенда и прогресс исследования | [FacilityMap.uxml](../Assets/EchoSound/UI/FacilityMap.uxml) |
| Ячейка комнаты и соединение | [Room.uxml](../Assets/EchoSound/UI/Room.uxml) и [Link.uxml](../Assets/EchoSound/UI/Link.uxml) |
| Прицел, шкалы здоровья и выносливости, индикатор шума и микрофон | [HUD.uxml](../Assets/EchoSound/UI/HUD.uxml) |
| Груз, таймер эвакуации и итог вылазки | [HUD.uxml](../Assets/EchoSound/UI/HUD.uxml) и [Debrief.uxml](../Assets/EchoSound/UI/Debrief.uxml) |
| Сухой док, магазин, примерка формы, экипаж и индикатор глубины | [Dock.uxml](../Assets/EchoSound/UI/Dock.uxml) и [Dock.uss](../Assets/EchoSound/UI/Dock.uss) |
| Пауза, подтверждение выхода и общие настройки | [Pause.uxml](../Assets/EchoSound/UI/Pause.uxml), [Confirm.uxml](../Assets/EchoSound/UI/Confirm.uxml), [Settings.uxml](../Assets/EchoSound/UI/Settings.uxml) |
| Записка, захват, смерть и лаборатория | [Record.uxml](../Assets/EchoSound/UI/Record.uxml), [Struggle.uxml](../Assets/EchoSound/UI/Struggle.uxml), [Death.uxml](../Assets/EchoSound/UI/Death.uxml), [Lab.uxml](../Assets/EchoSound/UI/Lab.uxml) |

Каждый экран открывается отдельно, в том числе если он скрыт в [Game.uxml](../Assets/EchoSound/UI/Game.uxml). Для просмотра контекстных подсказок в HUD временно снимите класс `hidden` и верните его перед сохранением. Палитра и кнопки общие в [Common.uss](../Assets/EchoSound/UI/Common.uss). Рамка и сетка карт находятся в [Atlas.uss](../Assets/EchoSound/UI/Atlas.uss). Векторные значки и иллюстрация лежат в [Art](../Assets/EchoSound/UI/Art). Щелчок меню настраивается на Audio Source объектов MainMenu и FirstPersonPlayer.

## Данные и проверка

Сохраняйте имена элементов и классы, по которым контроллеры находят кнопки, шкалы и подписи. Для перестановки элементов используйте Hierarchy. У строк секторов имена B1–B6, у соответствующих кнопок схемы — deck-B1–deck-B6. Название, глубина и подпись сложности берутся из выбранной строки. Порядок строк определяет сохранённый выбор, планировку и сложность. К исходному числу генератора прибавляется 10 000 за каждую строку выше выбранной.

Число комнат общее для всех секторов. [SectorThreat](../Assets/EchoSound/Scripts/Generation/SectorThreat.cs) задаёт число противников, удалённость от лифта, лимиты засад и вероятность атаки мимика. На B1 один сталкер появляется в самой дальней подходящей комнате. На B2 к нему добавляется мимик, а каждый следующий сектор добавляет по сталкеру. Охранники у дверей входят в общее число противников. Встроенные в комнаты ловушки считаются отдельно.

План комнат появляется в Play Mode. Геометрию определяет Level Generator. У компонента Facility Map можно заменить шаблоны Room Template и Link Template. В игре нажмите M, колесом измените масштаб от 1× до 3×. На увеличенном плане камера следует за игроком. Карта не ставит симуляцию на паузу.

В GenerationTest янтарный ромб обозначает обычную находку за 25–55 кредитов. Бирюзовый ромб и более высокий звук маяка указывают на награду за загадку стоимостью 65–95 кредитов. У каждой из [18 находок](readme/salvage.png) постоянная масса. Секстант весит 2 кг, самописец 5 кг, гребной винт 8 кг. Чем дальше от входа находится комната, тем выше цена добычи.

Наведите прицел на [находку в луче эхолокатора](readme/salvage-propeller.png), чтобы узнать её название, цену и массу. ЛКМ поднимает предмет, Q оставляет его на полу. Предметы массой 2 кг персонаж берёт правой рукой, а груз массой 5 или 8 кг [держит обеими руками](readme/salvage-propeller-grip.png). Если посмотреть под ноги, персонаж отведёт груз вправо. Вблизи звуковая волна проявляет контуры и рельеф [приборов](readme/salvage-gauge.png) без крупных точек.

С ранцем из магазина за 150 кредитов можно взять второй предмет. Первый автоматически переместится на спину. Чем тяжелее груз, тем медленнее игрок движется и тем быстрее устаёт при беге.

Пока игрок несёт добычу, на карте виден путь к комнате 01. Наведите прицел на контейнер справа от лифта и нажмите ЛКМ, чтобы сдать весь груз. Вверху слева видны сумма в контейнере и [предметы в руке и в ранце](readme/salvage-hand.png). Когда общая стоимость сданных и переносимых предметов достигает квоты, начинается обратный отсчёт. Сброс груза его не останавливает. В компоненте Extraction Mission на объекте Level Generator задаются квота (Quota) и время на возвращение (Escape Seconds). Падение и клавиша T возвращают переносимые предметы в исходные комнаты. В контейнере сохраняется всё сданное. Баланс пополняется при успешной эвакуации.

После правок запустите **EchoSound → Checks → Validate dry dock**. Проверка покажет пропавшие ссылки и переименованные элементы. Затем откройте [MainMenu.unity](../Assets/EchoSound/Scenes/MainMenu.unity), нажмите Play и выберите Sector chart. Проверьте выбор по списку и по схеме, затем Enter dry dock. Сонар стоит слева от центрального иллюминатора. Наведите взгляд на экран и нажмите E. По кругу пройдёт импульс, а в воде подсветятся скалы и обломки. Режим сканирования длится 2,8 секунды. За экраном пульта встреча с существом не должна запускаться. Слева от входа расположен магазин, справа находятся шкафчики. Чтобы открыть панель, подойдите и нажмите E. Внутри кабины E или M открывает выбор глубины. Кнопка Seal lift & descend запускает спуск. Back или Esc возвращает управление без спуска. В нижнем углу компас указывает направление к лифту, рядом отображается расстояние. У стекла при встрече с существом интерфейс скрывается. На уровне M открывает план, Esc ставит игру на паузу. При правке общего шаблона Settings проверьте его и в главном меню, и на паузе.

Префаб [Dry Dock](../Assets/EchoSound/Prefabs/Dry%20Dock.prefab) содержит палубу, десять точек появления, шкафчики и лифт. CrewManifest хранит места и готовность. В кооперативе через Steam или LAN заняты до шести мест из десяти. Модели дока, обитателей океана и нижней станции редактируются в [DryDock.blend](../Art/Interiors/DryDock.blend) и экспортируются через [export.py](../Art/Interiors/export.py) с аргументом `-- DryDock`. DockCurrent отслеживает расстояние до стекла и направление взгляда. Для проверки подойдите к любому из трёх иллюминаторов и задержите взгляд на воде. За открытой картой встреча не начинается. Для повтора отойдите к лифту и вернитесь к стеклу спустя 68 секунд с начала встречи. Скалы, дно впадины, опоры с фонарями, затонувшая подлодка и косяки рыб входят в сетку Trench. У существа Watcher отдельная сетка. Если остаться в центре зала, оно не появится. Объекты Water и Glass используют одну сетку. Water задаёт маску океана, Glass рисует взвесь перед существом. DockLens строит отражение зала и отключается при спуске. Слой 29 выделен под пол Deck, чтобы он не попадал в собственное отражение.

В [виде снизу](readme/shaft-light.png) лучи проходят над рубкой подлодки. При проверке поверните камеру вверх и в стороны прямо у стекла. В [TrenchLight.cginc](../Assets/EchoSound/Shaders/TrenchLight.cginc) положение лучей задают три слоя взвеси в координатах дока.

Для [модели Watcher](readme/watcher-blender.png) и дальнего существа Drifter сохранён [скрипт Blender](../Art/Interiors/watcher.py). В фоновом режиме передайте ему через `--` путь к существующей папке для промежуточного файла. Скрипт пересобирает обе модели в копии DryDock.blend. При ручном редактировании сохраняйте координаты Finish для движения щупалец и альфа-канал Pigment для затенения складок. При проверке [встречи в игре](readme/at-the-glass.mp4) учтите резкий звук на восьмой секунде. В начале и конце сцены силуэт должен полностью растворяться в воде.

[Дальнее существо Drifter](readme/eye.mp4) проплывает за подлодкой каждые 47 секунд. Остановитесь в пяти метрах от центрального окна и пройдите вбок. Зрачок должен следить за камерой. В отражении на палубе сохраняется одно и то же направление взгляда. Движение Drifter независимо от броска Watcher. Проверяйте появление и уход каждого существа отдельно.

При подходе ближе 4,65 м к любому из трёх окон Watcher реагирует на непрерывный взгляд в воду. Время ожидания меняется от 2,26 до 3,64 секунды. Удар приходится на 0,15 секунды от начала звукового файла. Чтобы пересобрать звук из исходных эффектов, запустите [glass_strike.py](../Art/Interiors/glass_strike.py) в корне проекта с NumPy и SciPy.

В комнате 01 материалы EmergencyLights и ReturnLift используют непрозрачную очередь отрисовки. Эхолокация обрабатывает их вместе с остальным уровнем. Проверьте двери после спуска в тишине и при ходьбе. В тишине остаётся интерфейс с сообщением о квоте. Двери, другие водолазы и собственные руки проявляются только в пределах звуковой волны.

Полоска Echo в примерочной показывает цвет волны выбранной формы. При шаге, беге, прыжке, приземлении или голосовом сигнале EcholocationManager получает цвет ткани у источника звука и сохраняет его до конца импульса. Яркость выравнивается, чтобы даже в тёмном костюме было видно дорогу. Цвет полос на форме на эхо не влияет.

Для проверки [двух волн](readme/crew-echo.png) откройте EchoSound → Open player showcase и запустите сцену. Нажмите F для вида от первого лица и E для эхолокации. Пробел создаёт импульс от вашего персонажа, левый Shift с пробелом — от второго водолаза.

В [DockOutfitter.cs](../Assets/EchoSound/Scripts/Testing/DockOutfitter.cs) задаются цены и цвета. Палитра собирается при запуске. Примерка меняет отдельную модель, покупка и выбор формы сохраняются локально через PlayerPrefs. Имена расцветок и идентификаторы снаряжения входят в ключи сохранения. Покупки списываются из банка успешных вылазок.

В GenerationTest поле **Spawn Room** у Level Generator ссылается на [Room_Lift](../Assets/EchoSound/Prefabs/Rooms/Room_Lift.prefab). Для этой комнаты генератор оставляет один выход в сектор. После высадки створки закрываются. При взгляде на лифт вблизи подсказка `lift-lock` показывает сумму в контейнере и квоту. Створки откроются, когда в контейнере наберётся нужная сумма. Для эвакуации войдите в кабину с пустыми слотами.

## Исходники оформления

Шрифты Barlow Condensed, Inter и Roboto Mono входят в проект. Уведомления о лицензиях хранятся в [StreamingAssets/Notices/UI](../Assets/StreamingAssets/Notices/UI).

Фон [Descent.png](../Assets/EchoSound/UI/Art/Descent.png) создан встроенным ImageGen. Исходный запрос сохранён для повторной генерации.

> Use case: stylized-concept. A cinematic 16:9 widescreen full-bleed key art background for an original survival horror game about navigating a pitch-dark bunker by echolocation. No interface or text whatsoever. A huge, decaying circular industrial blast door deep in a subterranean service tunnel, offset decisively to the RIGHT at 73% across the frame. A lone tiny dark explorer seen from behind in rugged industrial gear with a simple pack and a pinprick amber lamp stands in front of this towering open circular portal, dwarfed, silhouetted by a cold pale luminous blue-green fog far inside. Dirty wet floor and shallow puddles reflecting light, a few dim safety orange lights on the right, dangling cables, pipes, riveted steel ribs, vapor, film grain. An otherworldly echolocation pulse traces the architecture: thousands of intricate fine glimmering icy cyan point-cloud dots forming concentric circular contours over the door and faint topographical ripples hugging the floor, dissolving into darkness, evocative of a spatial LiDAR scan. Blending grounded photorealistic art direction with a spectral stippled illustration. Stark negative space: the entire LEFT 45 percent is near-black shadow fading to very subtle texture, reserved empty for typography to be added later. Strong silhouette at right third, incredibly atmospheric, haunting, vast scale and depth, artful, restrained, crisp detail. Inky petroleum black, desaturated teal, ivory highlights with very sparse signal-orange accents. No writing, letters, graphics, HUD, logos, borders or watermark.
