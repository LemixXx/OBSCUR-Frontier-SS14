# Вклад OBSCUR / OBSCUR contributions

OBSCUR — русскоязычный форк [Frontier Station 14](https://github.com/new-frontiers-14/frontier-station-14)
(который сам является форком [Space Station 14](https://github.com/space-wizards/space-station-14))
на движке [Robust Toolbox](https://github.com/space-wizards/RobustToolbox).

- Исходный код OBSCUR: <https://github.com/LemixXx/OBSCUR-Frontier-SS14>
- Голосовой прокси (отдельный репозиторий): <https://github.com/LemixXx/voice-proxy-ss14>
- Лицензия проекта в целом: **AGPL-3.0** (см. [LEGAL.md](LEGAL.md),
  `LICENSE-AGPLv3.txt`, `COPYRIGHT-AGPLv3.txt`); код Space Station 14 — MIT,
  ассеты — по `meta.json`/`attributions.yml` в соответствующих местах.
- Авторство собственных изменений: **OBSCUR contributors** (Copyright (c) 2026).

Этот файл — реестр **собственного** вклада OBSCUR. Он составлен по фактическому содержимому
дерева: за базу сравнения взят апстрим-коммит Frontier `3419fe44` («Enable Spessmass on Trade
Mall (#5067)»), от которого делался форк. «Присутствует в коде» ниже не означает «доведено до
продакшена» или «включено на сервере» — это только констатация наличия файлов и связей.

## Собственные подсистемы и крупные доработки OBSCUR

### Голосовая подсистема SS14

Голосовой чат по близости (proximity), TTS и голосовая рация PDA: сервер SS14 — источник
правды (имя, зона, позиция, режим, радиусы, громкость), клиент проигрывает поток PCM,
рисует оверлей говорящего и вкладку Options → Voice.

- Shared: `Content.Shared/_NF/Voice/` (`VoiceStateComponent.cs`, `VoiceEvents.cs`,
  `VoiceLimits.cs`, `TtsEvents.cs`, `TtsText.cs`, `VoiceRadioUi.cs`, `VoiceRelayEvents.cs`)
- Server: `Content.Server/_NF/Voice/` (`VoiceServerSystem.cs`, `VoiceListenSocket.cs`,
  `TtsServerSystem.cs`, `TtsLocalEvents.cs`, `VoiceRadioServerSystem.cs`,
  `VoiceRadioCartridgeComponent.cs`)
- Client: `Content.Client/_NF/Voice/` (аудиоплееры, `VoiceClientSystem.cs`,
  `VoiceSpeakingOverlay.cs`, `UI/VoiceTab.xaml(.cs)`, `UI/VoiceWelcomeWindow.xaml(.cs)`),
  `Content.Client/_NF/CartridgeLoader/Cartridges/VoiceRadioUi.cs` и `VoiceRadioUiFragment.xaml(.cs)`
- Настройки/локализация: `Content.Shared/_NF/CCVar/VoiceCVars.cs`,
  `Content.Client/Options/UI/OptionsMenu.xaml`, `Resources/Locale/*/_NF/voice.ftl`,
  `Resources/keybinds.yml`
- Тест: `Content.IntegrationTests/Tests/_NF/Voice/VoiceIntegrationTest.cs`
- Сам прокси — **не в этом репозитории**, а в <https://github.com/LemixXx/voice-proxy-ss14>.

### Autodoc (автохирургия)

Серверная машина, которая выполняет операции на пристёгнутом пациенте через те же определения
операций, что и ручная хирургия; UI, прототип машины, рецепты и тест.

- `Content.Shared/_NF/Autodoc/` (`AutodocBui.cs`, `AutodocComponent.cs`, `AutodocVisuals.cs`)
- `Content.Server/_NF/Autodoc/AutodocSystem.cs`
- `Content.Client/_NF/Autodoc/` (`AutodocWindow.xaml.cs`, `AutodocBodyDiagram.cs`,
  `AutodocAppearanceSystem.cs`, `AutodocBoundUserInterface.cs`)
- `Resources/Prototypes/_NF/Entities/Structures/Machines/autodoc.yml`,
  `Resources/Prototypes/_NF/Recipes/Lathes/medical.yml`,
  `Resources/Prototypes/_NF/Recipes/Lathes/robotics.yml`,
  `Resources/Prototypes/_NF/Research/techtree.yml`
- `Content.IntegrationTests/Tests/_NF/Autodoc/AutodocTest.cs`

### Хирургия (операционный стол, органы и конечности)

Система операций на операционном столе (извлечение/имплантация органов, ампутация,
прикрепление частей, лечение ран), UI, киберконечности и функциональные органы.
Отдельные идеи/аналоги поведения — Starlight (MIT, см. комментарии в коде).

- Shared: `Content.Shared/_NF/Surgery/` (`SurgeryBui.cs`, `SurgeryDoAfterEvent.cs`,
  `SurgeryTableComponent.cs`, `SurgeryToolComponent.cs`, `CyberlimbComponent.cs`,
  `FunctionalOrganComponent.cs`, `SelfBreathingOrganComponent.cs`)
- Server: `Content.Server/_NF/Surgery/` (`SurgerySystem.cs`, `CyberlimbSystem.cs`,
  `OrganEffectsSystem.cs`, `VitalOrganSystem.cs`)
- Client: `Content.Client/_NF/Surgery/` (`SurgeryWindow.xaml(.cs)`,
  `SurgeryBoundUserInterface.cs`)
- Контент: `Resources/Prototypes/_NF/Body/Parts/cyberlimbs.yml`,
  `Resources/Prototypes/_NF/Body/Organs/cyber_organs.yml`,
  `Resources/Locale/en-US/_NF/medical/surgery.ftl` (+ ru-RU),
  изменённый `Resources/Prototypes/Entities/Structures/Furniture/Tables/operating_table.yml`
  (добавлены `SurgeryTable`, `UserInterface` и описание)

### Банковские ячейки хранения

Персистентное предметное хранилище поверх банка Frontier: ячейки на аккаунт (ключ —
`UserId`), хранение в БД (транзакционно), лог действий, команды и тест.

- `Content.Server/_NF/Bank/BankSystem.Storage.cs`,
  `Content.Server/_NF/Bank/Commands/BankStorageCommands.cs`,
  изменённые `Content.Server/_NF/Bank/ATMSystem.cs`, `BankSystem.cs`,
  `Content.Client/_NF/Bank/` и `Content.Shared/_NF/Bank/`
- `Content.Shared/_NF/CCVar/NFCCVars.cs` (CVar'ы `bank.storage_*`),
  `Content.Shared.Database/LogType.cs`
- Миграции: `Content.Server.Database/Migrations/{Sqlite,Postgres}/*_BankStorageItems.*`,
  `Content.Server.Database/Model.cs`
- `Content.IntegrationTests/Tests/_NF/Bank/BankStorageTest.cs`

### Персистентность шаттлов игрока

Сохранение шаттлов, принадлежащих игрокам (`ShuttleComponent` + `ShuttleDeedComponent`),
в БД между раундами/рестартами и восстановление на карте (включая содержимое контейнеров).

- `Content.Server/_NF/Persistence/Systems/ShuttlePersistenceSystem.cs`,
  `Content.Server/_NF/Persistence/Commands/PersistShuttlesCommands.cs`,
  `Content.Server/_NF/Persistence/Components/PersistedShuttleAnchorComponent.cs`
- `Content.Shared/_NF/Persistence/SharedShuttlePersistenceSystem.cs`
- Миграции: `Content.Server.Database/Migrations/{Sqlite,Postgres}/*_PersistedShuttles.*`,
  изменённые `Content.Server.Database/Model.cs`, `Content.Server/Database/*`
- `Content.IntegrationTests/Tests/_NF/Persistence/ShuttlePersistenceTest.cs`

### Консоль пилота и тактический HUD шаттлов (v2)

Собственные доработки консоли шаттла: палитра/стили HUD, векторные иконки, серверный снимок
`HudState`, экраны NAV/MAP/DOCK и оболочка консоли v2. Часть слоёв (звёздная система, радар,
вооружение) опирается на портированные системы `_LuaM`/`_FarHorizons`/`_Mono`/`_Crescent` —
они перечислены в разделе «Порты», а не здесь.

- Client: `Content.Client/Shuttles/UI/ShuttleHudStyle.cs`, `ShuttleMapIcons.cs`,
  `ShuttleMapControl.Hud.cs`, `ShuttleNavControl.HudRadar.cs`, `MapScreen.xaml(.cs)`,
  `DockingScreen.xaml(.cs)`, `ShuttleConsoleWindow.xaml(.cs)`, `BaseShuttleControl.xaml.cs`,
  `DockObject.xaml(.cs)`, `Content.Client/_NF/Shuttles/UI/` (`NFShuttleDockControl.xaml(.cs)`,
  `NavScreen.xaml.cs`, `ShuttleConsoleWindow.xaml.cs`, `ShuttleNavControl.xaml.cs`)
- Server/Shared: `Content.Server/Shuttles/Systems/ShuttleConsoleSystem.Hud.cs`,
  `Content.Server/Shuttles/Components/ShuttleHudConsoleComponent.cs`,
  `Content.Shared/Shuttles/BUIStates/ShuttleHudState.cs`,
  `Content.Shared/Shuttles/Events/ShuttleHudCommandMessage.cs`
- Локализация: `Resources/Locale/en-US/_NF/shuttles/hud-*.ftl` (+ ru-RU)
- В этих файлах есть как минимум маркеры `OBSCUR`, но не все они — с нуля: см. комментарии
  `LuaM`/`Mono`/`Crescent` в изменённых файлах.

### Автопилот шаттла

Виртуальный пилот для пилотируемых шаттлов и беспилотных сеток, точка назначения из консоли,
отображение курса.

- `Content.Server/Shuttles/Systems/AutopilotSystem.cs`,
  `Content.Server/Shuttles/Systems/ShuttleConsoleSystem.Autopilot.cs`,
  `Content.Server/Shuttles/Components/AutopilotComponent.cs`
- `Content.Shared/Shuttles/Systems/AutopilotSteering.cs`,
  `Content.Shared/Shuttles/Events/AutopilotMessages.cs`
- Изменённые `Content.Server/Physics/Controllers/MoverController.cs`,
  `Content.Client/_NF/Shuttles/UI/NavScreen.xaml.cs`,
  `Content.Client/Shuttles/UI/ShuttleConsoleWindow.xaml.cs` и локализация
  `Resources/Locale/*/_NF/shuttles/hud-autopilot-waveK.ftl`

### Bluespace drive (BSS)

Ограничение FTL-прыжка пилотируемого шаттла: нужен заякоренный, запитанный и заряженный
привод; внутренние/системные прыжки исключены. Есть прототипы, рецепт и исследование.

- `Content.Server/Shuttles/Systems/BluespaceDriveSystem.cs`,
  `Content.Server/Shuttles/Systems/ShuttleSystem.BluespaceDrive.cs`,
  `Content.Server/Shuttles/Components/BluespaceDriveComponent.cs`,
  изменённые `Content.Server/Shuttles/Systems/ShuttleConsoleSystem.FTL.cs`,
  `ShuttleSystem.FasterThanLight.cs`, `ShuttleSystem.cs`
- Прототипы: `Resources/Prototypes/_NF/Entities/Structures/Shuttles/bluespace_drive.yml`,
  `Resources/Prototypes/_NF/Entities/Objects/Devices/bluespace_drive_circuitboard.yml`,
  `Resources/Prototypes/_NF/Recipes/Lathes/bluespace_drive.yml`,
  изменённый `Resources/Prototypes/_NF/Research/techtree.yml`
- Локализация: `Resources/Locale/en-US/shuttles/bluespace-drive.ftl` (+ ru-RU)

### Верфь, HUD верфи и парковка шаттлов

Доработки консоли верфи Frontier, экран/меню верфи, консоль парковки шаттлов
(сериализация шаттла в `UserData` и удаление из мира, возврат из парковки).

- Server: `Content.Server/_NF/Shipyard/Systems/ShuttleParkingSystem.cs`,
  `ShipyardSystem.Hud.cs`, `ShipyardEvents.cs`; изменённые
  `Content.Server/_NF/Shipyard/Systems/ShipyardSystem.cs`,
  `Content.Server/_NF/Shipyard/Systems/ShipyardSystem.Consoles.cs`
- Shared: `Content.Shared/_NF/Shipyard/` (`ShuttleParkingConsoleComponent.cs`,
  `BUI/ShuttleParkingConsoleInterfaceState.cs`, `BUI/ShipyardHudState.cs`,
  `BUI/ShipyardDockState.cs`, `Events/ShuttleParkingConsole*Message.cs`,
  `Events/ShipyardHudMessages.cs`, `Events/ShipyardConsoleSelectVesselMessage.cs`,
  `SharedShuttleParkingSystem.cs`)
- Client: `Content.Client/_NF/Shipyard/` (`UI/ShuttleParkingConsoleMenu.xaml(.cs)`,
  `UI/StationDockMapControl.xaml(.cs)`, `UI/ShipyardDockSchemeControl.cs`,
  `UI/VesselPreviewControl.xaml(.cs)`, `BUI/ShuttleParkingConsoleBoundUserInterface.cs`);
  изменённые `Content.Client/_NF/Shipyard/UI/ShipyardConsoleMenu.xaml(.cs)`,
  `VesselRow.xaml(.cs)`, `AtmosOptionButton.cs`
- Прототип/локализация: `Resources/Prototypes/_NF/Entities/Structures/Machines/Computers/computers_shuttle_parking.yml`,
  `Resources/Locale/*/_NF/shipyard/*.ftl`

### Блокировка консоли и FTL-lock

Блокировка консоли пилота (закрывает UI и снимает пилота; ставится верфью при передаче
шаттла или картой ID/PDA) и компонент FTL-lock для сцепленных шаттлов.

- `Content.Server/Shuttles/Systems/ShuttleConsoleLockSystem.cs`,
  `Content.Shared/Shuttles/Components/ShuttleConsoleLockComponent.cs`,
  `Content.Server/Shuttles/Components/FTLLockComponent.cs`
- Изменённые `Content.Server/Shuttles/Systems/ShuttleConsoleSystem.cs`,
  `Content.Server/Shuttles/Systems/ShuttleSystem.FasterThanLight.cs`,
  `Content.Server/_NF/Shipyard/Systems/ShipyardSystem.cs`

### Модель скорости шаттла

Переработанный потолок скорости: направленный предел масштабируется от тяги/массы и размера
сетки, с абсолютным максимумом (`ShuttleComponent.GetDirectionalMaxSpeed` и константы).

- `Content.Server/Shuttles/Components/ShuttleComponent.cs` (изменён)
- Связанные правки в `Content.Server/Shuttles/Systems/`,
  `Content.Server/Physics/Controllers/MoverController.cs`

### Donor uplink

Внутриигровое меню донорских покупок по тиру (`PatronTier` из auth-сессии, с dev-override
`donor_uplink.override_tier` и админ-командой `donor_uplink_set_tier`); лимиты получений
на раунд, список прототипов, локализация. **Не зависит** от `_NF/Subscriptions`.

- `Content.Shared/_NF/DonorUplink/` (`DonorTier.cs`, `DonorUplinkEvents.cs`,
  `DonorUplinkListingPrototype.cs`)
- `Content.Server/_NF/DonorUplink/` (`DonorUplinkSystem.cs`, `DonorUplinkSetTierCommand.cs`)
- `Content.Client/_NF/DonorUplink/` (`DonorUplinkClientSystem.cs`, окно и списки)
- `Resources/Prototypes/_NF/DonorUplink/listings.yml`,
  `Resources/Locale/*/_NF/donor-uplink/donor-uplink.ftl`,
  `Content.Shared/_NF/CCVar/NFCCVars.cs` (`donor_uplink.*`)

### Привязка Discord-аккаунта

Необязательная привязка через консольную команду `link <код>`: запрос к Discord bot link API
(`discord.link_api_url`, `discord.link_api_secret`), без привязки играть можно.

- `Content.Server/_NF/Discord/DiscordLinkCommand.cs`
- CVar'ы: `Content.Shared/_NF/CCVar/NFCCVars.cs` (`discord.link_api_url`, `discord.link_api_secret`)

### Лобби, редактор персонажа, масштаб тела и трейты

Доработки лобби и редактора персонажа: баннеры/скрытие оверлеев в лобби, фильтр чата лобби,
вкладки и сводная карточка редактора, экономика очков навыков/трейтов, ползунки роста и
ширины персонажа (с миграцией БД). Часть UI-основы и стилей в этих же файлах портирована из
`_LuaM` (маркеры `LuaM`), наши правки помечены `OBSCUR`.

- Изменённые: `Content.Client/Lobby/LobbyState.cs`, `LobbyUIController.cs`,
  `UI/LobbyGui.xaml(.cs)`, `UI/HumanoidProfileEditor.xaml(.cs)`,
  `UI/CharacterSetupGui.xaml(.cs)`, `UI/CharacterSetupGuiSavePanel.xaml(.cs)`,
  `Content.Client/Gameplay/GameplayState.cs`,
  `Content.Client/UserInterface/Systems/Chat/ChatUIController.cs`,
  `Content.Client/UserInterface/Systems/Chat/Widgets/ChatBox.xaml.cs`,
  `Content.Shared/Preferences/HumanoidCharacterProfile.cs`,
  `Content.Shared/Humanoid/SharedHumanoidAppearanceSystem.cs`,
  `Content.Shared/Humanoid/HumanoidAppearanceComponent.cs`
- Контент: `Resources/Prototypes/_NF/Traits/waveh_skills.yml`
- Миграция: `Content.Server.Database/Migrations/{Sqlite,Postgres}/*_ProfileBodyScale.*`,
  `Content.Server.Database/Model.cs`, `Content.Server/Database/*`,
  `Content.Client/Lobby/UI/HumanoidProfileEditor.xaml(.cs)`
- Локализация: `Resources/Locale/*/_NF/lobby/hud-*.ftl`

### Late-join пикер

Доработки окна выбора станции/вакансий (скрытие чата, заголовки, счётчики слотов, палитра).

- Изменённые `Content.Client/_NF/LateJoin/` (`Windows/PickerWindow.xaml(.cs)`,
  `Controls/*`, `ListItems/*`, `Extensions/StationJobInformationExtensions.cs`),
  `Content.Client/Lobby/UI/LobbyCharacterPreviewPanel.xaml`,
  локализация `Resources/Locale/*/_NF/latejoin/hud-join.ftl`
- В файлах одновременно присутствуют портированные элементы `_LuaM` и правки с маркером `OBSCUR`.

### Новый контент OBSCUR

- Медицинский шаттл «Hastle»: `Resources/Prototypes/_NF/Shipyard/hastle.yml`,
  `Resources/Maps/_NF/Shuttles/hastle.yml`,
  `Resources/ServerInfo/_NF/Guidebook/Shipyard/Hastle.xml`
- Трейты «Wave H»: `Resources/Prototypes/_NF/Traits/waveh_skills.yml`,
  `Resources/Locale/*/_NF/lobby/hud-editor*.ftl`
- Кибернетические конечности/органы для хирургии: см. раздел «Хирургия»

### Русская локализация

- `Resources/Locale/ru-RU/` — 1820 файлов `.ftl`; культура по умолчанию `ru-RU` и fallback
  `en-US` в `Content.Shared/Localizations/ContentLocalizationManager.cs`; новые ключи
  добавляются и в `en-US`, и в `ru-RU`.
- `Resources/ServerInfo/` — ~354 изменённых файла переведены на русский (включая гайдбук).
- Атрибуции сообществ-переводчиков: `Resources/Locale/ru-RU/ATTRIBUTION.txt`,
  `Resources/ServerInfo/ATTRIBUTION.txt` и таблица в `LEGAL.md`.
- Локализация не является целиком «написанной с нуля»: в ней есть переводы сообществ
  (Corvax/Syndicate, Forge Station, Sector Frontier 14, Monolith-DS, White Dream и др.) и
  машинный перевод с ручной правкой.

### Тесты OBSCUR

- `Content.IntegrationTests/Tests/_NF/Voice/VoiceIntegrationTest.cs`
- `Content.IntegrationTests/Tests/_NF/Autodoc/AutodocTest.cs`
- `Content.IntegrationTests/Tests/_NF/Bank/BankStorageTest.cs`
- `Content.IntegrationTests/Tests/_NF/Persistence/ShuttlePersistenceTest.cs`
- `Content.IntegrationTests/Tests/_NF/Subscriptions/SubscriptionSystemTest.cs`

## Заготовки и неиспользуемый код

- **`_NF/Subscriptions`** — файлы в коде есть (`Content.Shared/_NF/Subscriptions/`,
  `Content.Server/_NF/Subscriptions/SubscriptionSystem.cs`,
  `SubscriptionCommands.cs`, `Content.Shared/_NF/CCVar/SubscriptionCVars.cs`,
  `Resources/Prototypes/_NF/Subscriptions/groups.yml`,
  `Resources/Locale/en-US/_NF/subscriptions.ftl`,
  `Content.IntegrationTests/Tests/_NF/Subscriptions/SubscriptionSystemTest.cs`), но это
  **только синхронизация внешнего JSON-снапшота в `PlayerSubscriptionComponent`**: по коду
  компонент/группы никто, кроме самого `SubscriptionSystem`, его команд и теста, не читает —
  игровых эффектов/перков подписок нет. Это заготовка, а не работающая подписка.
- **`Resources/Prototypes/_NF/Subscriptions/groups.yml`** и тест проверяют только базовый
  слой (парсинг снапшота и приоритеты групп).
- При необходимости эти файлы можно удалить/переработать без влияния на остальные подсистемы.

## Порты и заимствования (не собственный вклад OBSCUR)

Полные атрибуции и лицензии — в [LEGAL.md](LEGAL.md), `COPYRIGHT-AGPLv3.txt`, а также в
`meta.json`/`attributions.yml` у ассетов. Ниже — только то, что реально добавлено/изменено
в этом снапшоте относительно базы Frontier `3419fe44`.

### Namespace-каталоги с добавленными файлами

`_WG` (+6964), `_LuaM` (+1447), `_Mono` (+535), `_CE` (+198), `_DV` (+176),
`_Starlight` (+102), `_Goobstation` (+97), `_FarHorizons` (+49), `_Lua` (+46),
`_Crescent` (+38), `_Impstation` (+29), `_RMC14` (+6), `_StarLight` (+1)
(числа — количество добавленных файлов относительно базы; включают код, прототипы,
локализацию, текстуры и звуки).

- `_LuaM`, `_Lua`, `_Mono`, `_FarHorizons`, `_CE` — Monolith-DS (AGPL-3.0) и его части
  (Wolfgate Planets, CrystallEdge ZLevels, Monolith/Far Horizons).
- `_WG` — Wolfgate Planets через Monolith-DS (AGPL-3.0).
- `_Crescent` — Hullrot (код AGPL-3.0; ассеты RMC-14 — CC-BY-SA-4.0).
- `_DV`, `_Starlight`, `_Goobstation`, `_Impstation`, `_RMC14`, `_StarLight` — файлы,
  добавленные в уже существовавшие namespace-каталоги сторонних форков (импортированные
  ассеты/код/локализация; см. их атрибуции в `LEGAL.md` и `meta.json`).
- `_LuaM/Captcha` (капча логина и защита от флуда подключений) — порт Monolith-DS,
  у нас только интеграция (`Content.Server/Connection/ConnectionManager.cs`,
  `Resources/ConfigPresets/_NF/frontier.toml`).

### Порты в файлах вне сторонних namespace

- `Content.Client/_NF/Botany/`, `Content.Server/_NF/Botany/`, `Content.Shared/_NF/Botany/`
  и изменение `Resources/Prototypes/Entities/Structures/soil.yml` — окно гидропоники:
  комментарии в коде: «Ported from space-wizards» / «LuaM botany tray window (ported to _NF)».
- `Content.Client/Shuttles/UI/ShuttleNavControl.StarSystem.cs`,
  `ShuttleMapControl.StarSystem.cs` — слой звёздной системы на радаре/карте, основан на
  портированных `_LuaM`/`_FarHorizons` (`StarSystem`).
- `Content.Server/Construction/ConstructionToolUseEvents.cs` — «Ported from Monolith-DS
  (AGPL-3.0)» (адаптация события длительности строительных инструментов).
- `Content.Shared/Charges/Components/LimitedChargesAmmoComponent.cs` — «Mono — whole file».
- `Content.Shared/Weapons/Ranged/Events/QueryFireRateMultiplierEvent.cs` — «Mono — whole file».
- `Content.Server/Damage/Components/DamageUserOnTriggerComponent.cs` — минимальная заглушка
  под компонент из донорского форка (пометка `OBSCUR` в файле).
- `Content.Server/NPC/HTN/Preconditions/KeyEqualsPrecondition.cs` — вспомогательный
  precondition для портированных HTN-задач (`Mono`/`LuaM`, Wave 10).
- Прочие изменённые файлы апстрима с маркерами `LuaM`/`Mono`/`WG`/`CE`/`Crescent`/`Frontier`
  — интеграция портов и их адаптация; см. поиск по маркерам и `LEGAL.md`.

### Про изменённые файлы апстрима (важно)

- Всего относительно базы `3419fe44` изменено 920 файлов апстрима (без учёта новых файлов).
- Из них **85** содержат в добавленных строках маркер `OBSCUR` (231 строка); остальные —
  это, в частности, перевод `Resources/ServerInfo` (354 файла), правки прототипов/ассетов
  (249 + 31 и др.), правки локализации и интеграция портов.
- Поэтому маркер `OBSCUR:` проставлен **не во всех** изменённых файлах; наличие файла в
  списке выше означает проверенное наличие соответствующего кода, а не автоматическую
  принадлежность каждой строки в нём OBSCUR.

## Как мы документируем изменения

- Новый собственный код — в `_NF`-каталогах (`Content.*/_NF/<подсистема>/`,
  `Resources/Prototypes/_NF/`, `Resources/Locale/*/_NF/`); для будущих самостоятельных
  систем рассматривается отдельный namespace `_Obscur`.
- Правки в файлах апстрима помечаются комментариями `OBSCUR:`, `OBSCUR port:` или
  `OBSCUR adaptation:` рядом с изменёнными строками (см. «Changes to upstream files» в
  [CONTRIBUTING.md](CONTRIBUTING.md)).
- Порты из чужих форков сохраняют заголовки/атрибуции источника и строку в таблице
  Attributions в [LEGAL.md](LEGAL.md); чужие атрибуции не удаляются.
- YAML-ассеты сохраняют `meta.json` и `attributions.yml`.

## Как добавить себя

1. Добавьте ник/имя в список OBSCUR contributors (строка про OBSCUR в [LEGAL.md](LEGAL.md)
   и `COPYRIGHT-AGPLv3.txt`).
2. Опишите свою подсистему в этом файле (раздел «Собственные подсистемы», пути и что
   реально есть в коде).
3. Не записывайте в собственный вклад портированный чужой код и не удаляйте чужие атрибуции.
