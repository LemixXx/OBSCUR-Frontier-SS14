# Вклад OBSCUR / OBSCUR contributions

OBSCUR — русскоязычный форк [Frontier Station 14](https://github.com/new-frontiers-14/frontier-station-14)
(сам форк [Space Station 14](https://github.com/space-wizards/space-station-14)) на движке
[Robust Toolbox](https://github.com/space-wizards/RobustToolbox).

- Исходный код OBSCUR: <https://github.com/LemixXx/OBSCUR-Frontier-SS14>
- Голосовой прокси (отдельный репозиторий): <https://github.com/LemixXx/voice-proxy-ss14>
- Лицензия проекта в целом: **AGPL-3.0** (см. [LEGAL.md](LEGAL.md),
  `LICENSE-AGPLv3.txt`, `COPYRIGHT-AGPLv3.txt`); код апстрима Space Station 14 — MIT,
  ассеты — по `meta.json`/`attributions.yml` в соответствующих местах.
- Авторство собственных изменений: **OBSCUR contributors** (Copyright (c) 2026), если в
  конкретном файле не указано иное. Чужие атрибуции не перезаписываются: порты сторонних
  форков перечислены отдельным разделом ниже и в таблице Attributions в [LEGAL.md](LEGAL.md).

> Этот файл — реестр **собственного** вклада OBSCUR поверх Frontier/SS14. Код, портированный
> из других форков (`_LuaM`, `_Mono`, `_WG`, `_CE`, `_Crescent` и др.), собственным вкладом
> не считается: он вынесен в раздел [«Порты сторонних форков»](#порты-сторонних-форков).
> Статус ниже означает только «реализация присутствует в дереве исходников»; он не является
> утверждением о продакшен-готовности там, где это явно не следует из кода/тестов.

## Собственные подсистемы OBSCUR

| Подсистема | Что сделано | Основные пути |
|---|---|---|
| Русская локализация (по умолчанию) | Культура по умолчанию `ru-RU` с fallback `en-US`; русская локализация игры и `ServerInfo` (гайдбук), собранная из сообществ-переводчиков (атрибуции — в `ATTRIBUTION.txt`) и машинного перевода с ручной правкой; новые ключи OBSCUR добавлены и в `en-US`, и в `ru-RU`. | `Resources/Locale/ru-RU/` (~1820 файлов `.ftl`), `Resources/Locale/ru-RU/ATTRIBUTION.txt`, `Resources/ServerInfo/` (+ `ATTRIBUTION.txt`), `Content.Shared/Localizations/ContentLocalizationManager.cs` (`Culture = "ru-RU"`), ключи `_NF/voice.ftl`, `_NF/lobby/hud-*.ftl`, `_NF/shuttles/hud-*.ftl`, `_NF/surgery/hud-autodoc.ftl` в обеих культурах |
| Голосовой proximity-чат (SS14) | Игрок в браузере, голос из игры: сервер SS14 — источник правды (имя, зона, позиция, режим, радиусы, громкость, PTT), прокси маршрутизирует PCM только в той же зоне и радиусе режима; вкладка Options → Voice, оверлей говорящего над головой и локальный HUD голоса; TTS (Piper через прокси) для русских радио-сообщений и анонсов; голосовые радиоканалы PDA (картридж, слоты A/B). Документация протокола — в корне воркспейса (`VOICE_SS14.md`), API прокси — в его репозитории. | `Content.Shared/_NF/Voice/`, `Content.Shared/_NF/CCVar/VoiceCVars.cs`, `Content.Server/_NF/Voice/` (`VoiceServerSystem.cs`, `TtsServerSystem.cs`, `VoiceRadioServerSystem.cs`), `Content.Client/_NF/Voice/` (`VoiceClientSystem.cs`, `VoiceSpeakingOverlay.cs`, `UI/VoiceTab.xaml(.cs)`), `Content.Shared/Input/ContentKeyFunctions.cs`, `Content.Client/Input/ContentContexts.cs`, `Resources/ConfigPresets/Build/development.toml` (секция `[voice]`), тесты `Content.IntegrationTests/Tests/_NF/Voice/VoiceIntegrationTest.cs` |
| Голосовой прокси (voice-proxy) | Отдельный сервис (ASP.NET Core + браузерная страница): сессии/зоны/радиусы, WebSocket-аудио (16 кГц моно PCM), индикатор громкости говорящего, локальный TTS (Piper), полигон без токена для проверки. В этом репозитории не находится, упомянут здесь как часть голосовой подсистемы OBSCUR. | Отдельный репозиторий <https://github.com/LemixXx/voice-proxy-ss14> (`Program.cs`, `VoiceApi.cs`, `VoiceHub.cs`, `TtsApi.cs`, `wwwroot/`, `tests/`) — см. его `README.md` |
| Autodoc (автохирургия) | Автоматическая хирургическая машина поверх собственной хирургической системы: компонент и BUI в Shared, серверная система операций, клиентское окно со схемой тела, прототип и спрайт машины. | `Content.Shared/_NF/Autodoc/`, `Content.Server/_NF/Autodoc/AutodocSystem.cs`, `Content.Client/_NF/Autodoc/` (`AutodocWindow.xaml.cs`, `AutodocBodyDiagram.cs`), `Resources/Prototypes/_NF/Entities/Structures/Machines/autodoc.yml`, `Resources/Textures/_NF/Structures/Machines/autodoc.rsi/meta.json`, `Resources/Locale/*/_NF/surgery/hud-autodoc.ftl`, тест `Content.IntegrationTests/Tests/_NF/Autodoc/AutodocTest.cs` |
| HUD лобби и редактор персонажа | Переработанное лобби: баннеры, фильтр лобби-чата, скрытие внутриигровых оверлеев в лобби/редакторе; редактор персонажа (вкладки editor/editor2…, сводная карточка, свотчи), экономика навыков персонажа (стартовые очки черт). | `Content.Client/Lobby/LobbyState.cs`, `LobbyUIController.cs`, `UI/LobbyGui.xaml.cs`, `UI/HumanoidProfileEditor.xaml.cs`, `UI/CharacterSetupGui.xaml.cs`, `Content.Client/_LuaM/Stylesheets/LobbyHudStyles.cs`, `Content.Shared/Preferences/HumanoidCharacterProfile.cs` (skills economy), `Content.Client/UserInterface/Systems/Chat/` (фильтр лобби-чата, подавление бабблов вне игры), локализация `Resources/Locale/*/_NF/lobby/hud-lobby*.ftl`, `hud-editor*.ftl` |
| Late-join пикер | Адаптации окна выбора станции/вакансий: скрытие чата на время пикера, локализованный заголовок, счётчики слотов в отдельной колонке, палитра лобби. | `Content.Client/_NF/LateJoin/` (`Windows/PickerWindow.xaml(.cs)`, `Controls/*`, `ListItems/*`, `Extensions/StationJobInformationExtensions.cs`) |
| Тактический HUD шаттлов (консоль пилота) | Серверный снимок `HudState` (телеметрия, объекты сектора, цель, маркер) и клиентская обвязка: консоль v2 со статус-полосой и панелью режимов, NAV-радар (точка собственного корабля, дальномерные кольца, роза ветров), MAP сектора (объекты/маршрут/БСС), DOCK (стыковочные порты, выравнивание, синхронизация БСС), общие стили/палитра и векторные иконки HUD. | Сервер: `Content.Server/Shuttles/Systems/ShuttleConsoleSystem.Hud.cs`, `Content.Server/Shuttles/Components/ShuttleHudConsoleComponent.cs`; Shared: `Content.Shared/Shuttles/BUIStates/ShuttleHudState.cs`, `Content.Shared/Shuttles/Events/ShuttleHudCommandMessage.cs`; клиент: `Content.Client/Shuttles/UI/ShuttleHudStyle.cs`, `ShuttleNavControl.HudRadar.cs`, `ShuttleMapControl.Hud.cs`, `ShuttleMapControl.StarSystem.cs`, `ShuttleMapIcons.cs`, `MapScreen.xaml(.cs)`, `DockingScreen.xaml(.cs)`, `DockObject.xaml.cs`, `ShuttleConsoleWindow.xaml(.cs)`, `BaseShuttleControl.xaml.cs`, а также `Content.Client/_NF/Shuttles/`; локализация `Resources/Locale/*/_NF/shuttles/hud-*.ftl`, `shuttles/console.ftl` |
| Автопилот шаттла | Установка точки назначения и включение автопилота из консоли NAV (цель X/Y, статус и дистанция), виртуальный пилот на сервере, пунктирная линия курса на NAV-радаре. | `Content.Server/Shuttles/Systems/AutopilotSystem.cs`, `ShuttleConsoleSystem.Autopilot.cs`, `Content.Server/Shuttles/Components/AutopilotComponent.cs`, `Content.Shared/Shuttles/Systems/AutopilotSteering.cs`, `Content.Shared/Shuttles/Events/AutopilotMessages.cs`, `Content.Server/Physics/Controllers/MoverController.cs` (пометка OBSCUR), клиент: `Content.Client/_NF/Shuttles/UI/NavScreen.xaml.cs`, `ShuttleConsoleWindow.xaml.cs`, `Content.Client/Shuttles/UI/NavScreen.xaml` |
| Bluespace drive (BSS) | Привод для FTL-прыжка пилотируемого шаттла: прыжок разрешён только при заякоренном, запитанном и заряженном приводе; отказ показывается игроку всплывающим сообщением; схема и исследование в техдереве. | `Content.Server/Shuttles/Systems/BluespaceDriveSystem.cs`, `ShuttleSystem.BluespaceDrive.cs`, `Content.Server/Shuttles/Components/BluespaceDriveComponent.cs`, `Content.Server/Shuttles/Systems/ShuttleSystem.FasterThanLight.cs`, `ShuttleConsoleSystem.FTL.cs`, прототипы `Resources/Prototypes/_NF/Entities/Structures/Shuttles/bluespace_drive.yml`, `.../Objects/Devices/bluespace_drive_circuitboard.yml`, рецепт `Resources/Prototypes/_NF/Recipes/Lathes/bluespace_drive.yml`, `Resources/Prototypes/_NF/Research/techtree.yml` |
| Персистентность шаттлов игрока | Сохранение принадлежащих игрокам шаттлов между раундами/рестартами в БД (сериализация сущности с содержимым контейнеров), восстановление после перезапуска, админ-команды. | `Content.Server/_NF/Persistence/` (`Systems/ShuttlePersistenceSystem.cs`, `Commands/PersistShuttlesCommands.cs`, `Components/PersistedShuttleAnchorComponent.cs`), `Content.Shared/_NF/Persistence/SharedShuttlePersistenceSystem.cs`, `Content.Server.Database/Model.cs`, тест `Content.IntegrationTests/Tests/_NF/Persistence/ShuttlePersistenceTest.cs` |
| Банковские ячейки хранения | Персистентное предметное хранилище поверх банка Frontier: ячейки на аккаунт (ключ — UserId), переживают раунды и рестарты, запись в БД транзакционна; тип лога для аудита «положил/забрал». База банка/ATM — Frontier (`_NF/Bank`), надстройка ячеек — вклад OBSCUR. | `Content.Server/_NF/Bank/BankSystem.Storage.cs`, `Content.Server/_NF/Bank/Commands/BankStorageCommands.cs`, `Content.Shared/_NF/Bank/BUI/BankStorageCellInfo.cs`, `Content.Shared/_NF/Bank/Events/BankStorageMessages.cs`, `Content.Shared/_NF/Bank/Components/BankStorageBlockedComponent.cs`, CVar’ы в `Content.Shared/_NF/CCVar/NFCCVars.cs`, `Content.Shared.Database/LogType.cs`, `Content.Server.Database/Model.cs`, тест `Content.IntegrationTests/Tests/_NF/Bank/BankStorageTest.cs` |
| Подписки сайта и donor-uplink | Синхронизация донорских групп с сайта (cloddd): сервер периодически читает JSON-снапшот донатов и зеркалит активную группу на персонажа (`PlayerSubscriptionComponent`); меню donor-uplink покупки предметов под уровень донатера (`PatronTier`/override). Базовый Frontier-рынок/экономика этим не подменяются — это надстройка поддержки проекта. | `Content.Shared/_NF/Subscriptions/`, `Content.Server/_NF/Subscriptions/` (`SubscriptionSystem.cs`, `SubscriptionCommands.cs`), `Resources/Prototypes/_NF/Subscriptions/groups.yml`, `Content.Shared/_NF/DonorUplink/`, `Content.Server/_NF/DonorUplink/`, `Content.Client/_NF/DonorUplink/`, тест `Content.IntegrationTests/Tests/_NF/Subscriptions/SubscriptionSystemTest.cs` |
| Брендинг и серверная конфигурация | Логотип и заголовок окна OBSCUR, имя сервера в пресетах, отключённый votekick, локальный dev-пресет голоса. | `Resources/Textures/Logo/logo.svg`, `Resources/Textures/_NF/Logo/logo.svg`, `Resources/manifest.yml`, `Content.Client/MainMenu/UI/MainMenuControl.xaml.cs`, `Content.Client/GameTicking/Managers/TitleWindowManager.cs`, `Resources/ConfigPresets/_NF/frontier.toml`, `Resources/ConfigPresets/Build/development.toml` |
| Точечные правки апстрима | Мелкие, но намеренные изменения в файлах Frontier/SS14, каждая помечена маркером `OBSCUR:` (см. ниже): капча/флуд-защита логина в пресете (сама реализация — порт Monolith-DS, раздел ниже), отключение голосований за votekick, `VoiceRadioCartridge` в PDA, коллизия hitscan под щиты кораблей, дальнейший радиус IFF компьютеров, изоляция падений отдельных NPC HTN (OBSCUR/LuaM), убранные greeting-радио/лоадаут новичка. | Файлы с маркерами `OBSCUR:`/`OBSCUR port:`/`OBSCUR adaptation:` в `Content.Client`, `Content.Server`, `Content.Shared`, `Resources/Prototypes` (перечень не перечисляется здесь построчно — его воспроизводит поиск по маркеру); примеры: `Content.Server/Voting/`, `Content.Server/NPC/HTN/HTNSystem.cs`, `Resources/Prototypes/Entities/Objects/Devices/pda.yml`, `Resources/Prototypes/_NF/Entities/Markers/greeting.yml`, `Resources/ConfigPresets/_NF/frontier.toml` |

### Интеграционные тесты OBSCUR

Собственные тесты лежат рядом с подсистемами в `Content.IntegrationTests/Tests/_NF/`:
`Voice/VoiceIntegrationTest.cs`, `Autodoc/AutodocTest.cs`, `Bank/BankStorageTest.cs`,
`Persistence/ShuttlePersistenceTest.cs`, `Subscriptions/SubscriptionSystemTest.cs`
(остальные файлы в этом каталоге — тесты Frontier, не вклад OBSCUR).

## Порты сторонних форков

Следующий код **не является собственным вкладом OBSCUR**. Это порты из других форков
с сохранением исходных атрибуций и лицензий; подробности и ссылки на исходные репозитории —
в таблице Attributions в [LEGAL.md](LEGAL.md), условия для ассетов — в их `meta.json` /
`attributions.yml`. Вклад OBSCUR здесь — только адаптация порта к этому форку (пометки
`OBSCUR port:` / `OBSCUR adaptation:` в соответствующих файлах).

| Namespace | Что портировано | Источник (подробно — в LEGAL.md) |
|---|---|---|
| `_LuaM`, `_Lua`, `_FarHorizons` | Monolith-DS: в т.ч. капча логина и защита от флуда подключений (`Content.Server/_LuaM/Captcha/`, клиентское окно капчи), турели с IFF, космическая артиллерия, секторные аномалии, объявления, перформанс-CVar’ы | Monolith-DS, AGPL-3.0 |
| `_Mono` | Monolith: в т.ч. FireControl, кортикальный бурильщик (CorticalBorer), корабельные HTN-операторы (Wave 10: `ShipMoveToOperator`, `ShipFireGunsOperator`), бур и артефакты | Monolith-DS (Monolith / Far Horizons), AGPL-3.0 |
| `_WG` | Планеты Wolfgate через Monolith-DS: процедурная генерация, орбитальный полёт, биомы, совместимые компоненты/тайлы под этот форк | Monolith-DS (Wolfgate Planets; origin: Wolfgate), AGPL-3.0 |
| `_CE` | CrystallEdge Z-уровни через Monolith-DS (гравитация планет, FTL-хопы) | Monolith-DS (CrystallEdge ZLevels), AGPL-3.0 |
| `_Crescent` | Hullrot: дроны и консоль дронов, щиты корабля; ассеты — RMC-14 (CC-BY-SA-4.0) | Hullrot (код, AGPL-3.0) / RMC-14 (ассеты) |

Русская локализация `Resources/Locale/ru-RU` и `Resources/ServerInfo` частично собрана из
сообществ-переводчиков (Corvax/Syndicate, Forge Station, Sector Frontier 14, Monolith-DS,
White Dream и др.) — список с лицензиями см. в Attributions в [LEGAL.md](LEGAL.md) и в
`Resources/Locale/ru-RU/ATTRIBUTION.txt` / `Resources/ServerInfo/ATTRIBUTION.txt`; это не
целиком «написанный с нуля» перевод OBSCUR.

## Как мы документируем изменения

- **Новый собственный код** помещается в Frontier-каталоги `_NF`
  (`Content.*/_NF/<подсистема>/`, `Resources/Prototypes/_NF/`, `Resources/Locale/*/_NF/`
  и т.д.) в namespace вида `Content.*._NF.<подсистема>`; для будущих самостоятельных
  систем проекта рассматривается отдельный каталог `_Obscur`.
- **Правки в файлах апстрима** (Frontier/SS14) обязательно помечаются комментариями
  `OBSCUR:`, `OBSCUR port:` или `OBSCUR adaptation:` рядом с изменёнными строками
  (по аналогии с `Frontier:` в «Changes to upstream files» в [CONTRIBUTING.md](CONTRIBUTING.md)) —
  это упрощает разрешение конфликтов при обновлении апстрима.
- **Порты из чужих форков** сохраняют заголовки/атрибуции источника в файлах и строку в
  таблице Attributions в [LEGAL.md](LEGAL.md); адаптации порта помечаются `OBSCUR adaptation:`.
- YAML-ассеты сохраняют `meta.json` и `attributions.yml`; чужие атрибуции не удаляются
  и не переписываются.

## Как добавить себя

Если вы участвовали в разработке OBSCUR:

1. Добавьте свой ник/имя в список OBSCUR contributors (строка про OBSCUR в
   [LEGAL.md](LEGAL.md) и `COPYRIGHT-AGPLv3.txt`) — конкретные имена не выдумываются:
   без явного указания авторства пишется коллективное «OBSCUR contributors».
2. В новых файлах указывайте заголовок с лицензией проекта (AGPL-3.0) и авторством
   по образцу уже существующих файлов `_NF`.
3. Правки апстрим-файлов помечайте маркером `OBSCUR:` (см. выше); новая подсистема
   должна быть отражена в таблице «Собственные подсистемы OBSCUR» в этом файле.
