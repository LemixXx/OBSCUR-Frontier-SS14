# OBSCUR

OBSCUR — русскоязычный сервер Space Station 14: форк [Frontier Station 14](https://github.com/new-frontiers-14/frontier-station-14) (сам форк [Space Station 14](https://github.com/space-wizards/space-station-14)) на движке [Robust Toolbox](https://github.com/space-wizards/RobustToolbox) (C#).

Это некоммерческий и неофициальный форк: проект не аффилирован с Frontier Station, Space Wizards Federation и разработчиками исходных игр. Исходники OBSCUR: <https://github.com/LemixXx/OBSCUR-Frontier-SS14>.

## Ссылки

- Исходный код OBSCUR: <https://github.com/LemixXx/OBSCUR-Frontier-SS14>
- Голосовой прокси (отдельный репозиторий): <https://github.com/LemixXx/voice-proxy-ss14>
- Апстрим: [Frontier Station 14](https://github.com/new-frontiers-14/frontier-station-14)
- Базовая игра: [Space Station 14](https://github.com/space-wizards/space-station-14) (через Steam)

## Наши изменения

Полный реестр собственного вклада OBSCUR (подсистемы, проверенные пути, заготовки, порты
сторонних форков и правила документирования) — в [CONTRIBUTIONS.md](CONTRIBUTIONS.md).
Кратко, что реально есть в коде:

- **Русская локализация по умолчанию** (`Resources/Locale/ru-RU/`, 1820 файлов; культура
  `ru-RU`, fallback `en-US`) и перевод `Resources/ServerInfo/`; часть переводов — из
  сообществ-переводчиков (атрибуции в `Resources/Locale/ru-RU/ATTRIBUTION.txt`,
  `Resources/ServerInfo/ATTRIBUTION.txt`).
- **Голосовая подсистема SS14**: `Content.Shared/_NF/Voice`, `Content.Server/_NF/Voice`,
  `Content.Client/_NF/Voice`, голосовая рация в `Content.Client/_NF/CartridgeLoader/`,
  вкладка Options → Voice, тест `VoiceIntegrationTest`. Сам прокси — отдельный репозиторий
  <https://github.com/LemixXx/voice-proxy-ss14>.
- **Autodoc**: `Content.{Shared,Server,Client}/_NF/Autodoc`,
  `Resources/Prototypes/_NF/Entities/Structures/Machines/autodoc.yml`, тест `AutodocTest`.
- **Хирургия**: `Content.{Shared,Server,Client}/_NF/Surgery`, операционный стол
  (`operating_table.yml`), киберконечности/органы (`Resources/Prototypes/_NF/Body/`),
  локализация `_NF/medical/surgery.ftl`.
- **Банковские ячейки**: `Content.Server/_NF/Bank/BankSystem.Storage.cs`, UI банка,
  миграции `*_BankStorageItems`, тест `BankStorageTest`.
- **Персистентность шаттлов**: `Content.Server/_NF/Persistence`, `Content.Shared/_NF/Persistence`,
  миграции `*_PersistedShuttles`, тест `ShuttlePersistenceTest`.
- **Консоль пилота и тактический HUD шаттлов v2**: `Content.Client/Shuttles/UI/`
  (`ShuttleHudStyle.cs`, `ShuttleMapIcons.cs`, `MapScreen`, `DockingScreen`,
  `ShuttleConsoleWindow`), `Content.Server/Shuttles/Systems/ShuttleConsoleSystem.Hud.cs`,
  `ShuttleHudState.cs`, `Content.Client/_NF/Shuttles/UI/`.
- **Автопилот**, **Bluespace drive (BSS)** и **модель скорости шаттла**:
  `Content.Server/Shuttles/Systems/AutopilotSystem.cs`, `BluespaceDriveSystem.cs`,
  `ShuttleComponent.cs`, прототипы `_NF/.../bluespace_drive*.yml`.
- **Верфь, HUD верфи и парковка шаттлов**, блокировка консоли/FTL-lock:
  `Content.Server/_NF/Shipyard/Systems/ShuttleParkingSystem.cs`, `ShipyardSystem.Hud.cs`,
  `Content.{Shared,Client}/_NF/Shipyard/`, `ShuttleConsoleLockSystem.cs`.
- **Donor uplink**: `Content.{Shared,Server,Client}/_NF/DonorUplink`,
  `Resources/Prototypes/_NF/DonorUplink/listings.yml` (тир из `PatronTier` auth-сессии).
- **Привязка Discord**: `Content.Server/_NF/Discord/DiscordLinkCommand.cs` (команда `link`).
- **Лобби, редактор персонажа, масштаб тела, трейты**: `Content.Client/Lobby/`,
  `Content.Shared/Preferences/HumanoidCharacterProfile.cs`, `Resources/Prototypes/_NF/Traits/waveh_skills.yml`,
  миграции `*_ProfileBodyScale`.
- **Late-join пикер**: `Content.Client/_NF/LateJoin/`.
- **Новый контент**: медшаттл «Hastle» (`Resources/Prototypes/_NF/Shipyard/hastle.yml`,
  `Resources/Maps/_NF/Shuttles/hastle.yml`), трейты Wave H.
- **Заготовки/неиспользуемое**: `_NF/Subscriptions` — в коде есть только синхронизация
  внешнего JSON в компонент, потребителей и игровых перков нет; подробнее в
  [CONTRIBUTIONS.md](CONTRIBUTIONS.md).

Порты сторонних форков (`_LuaM`, `_Lua`, `_Mono`, `_WG`, `_CE`, `_Crescent`, `_FarHorizons`,
`_DV`, `_Starlight`, `_Goobstation` и др.), включая ботанику и капчу, — **не собственный вклад
OBSCUR**; их атрибуции в [LEGAL.md](LEGAL.md) и [CONTRIBUTIONS.md](CONTRIBUTIONS.md).
Маркер `OBSCUR:` в изменённых файлах апстрима проставлен не везде (85 файлов с маркером из
920 изменённых), подробности — в [CONTRIBUTIONS.md](CONTRIBUTIONS.md).

## Сборка

1. Клонируйте репозиторий:
```shell
git clone https://github.com/LemixXx/OBSCUR-Frontier-SS14.git
```
2. Перейдите в папку проекта и выполните `RUN_THIS.py` для инициализации сабмодулей и загрузки движка:
```shell
cd OBSCUR-Frontier-SS14
python RUN_THIS.py
```
3. Соберите решение через `dotnet build` (сервер — `Content.Server`, клиент — `Content.Client`).

[Подробные инструкции по настройке сборки.](https://docs.spacestation14.com/en/general-development/setup.html)

## Лицензия

Read [LEGAL.md](LEGAL.md) for legal information regarding code licensing, including a table of attributions for each namespace within the codebase.

Most assets are licensed under CC-BY-SA 3.0 unless stated otherwise. Assets have their license and the copyright in the metadata file. Example.

Code taken from Emberfall was specifically relicensed under MIT terms with [permission from MilonPL](https://github.com/new-frontiers-14/frontier-station-14/pull/3607)

[2fca06eaba205ae6fe3aceb8ae2a0594f0effee0](https://github.com/new-frontiers-14/frontier-station-14/commit/2fca06eaba205ae6fe3aceb8ae2a0594f0effee0) was pushed on July 1, 2024 at 16:04 UTC

Most assets are licensed under [CC-BY-SA 3.0](https://creativecommons.org/licenses/by-sa/3.0/) unless stated otherwise. Assets have their license and copyright specified in the metadata file. For example, see the [metadata for a crowbar](https://github.com/new-frontiers-14/frontier-station-14/blob/master/Resources/Textures/Objects/Tools/crowbar.rsi/meta.json).

Note that some assets are licensed under the non-commercial [CC-BY-NC-SA 3.0](https://creativecommons.org/licenses/by-nc-sa/3.0/) or similar non-commercial licenses and will need to be removed if you wish to use this project commercially.
