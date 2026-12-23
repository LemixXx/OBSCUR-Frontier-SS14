# OBSCUR

OBSCUR — русскоязычный сервер Space Station 14: форк [Frontier Station 14](https://github.com/new-frontiers-14/frontier-station-14) (сам форк [Space Station 14](https://github.com/space-wizards/space-station-14)) на движке [Robust Toolbox](https://github.com/space-wizards/RobustToolbox) (C#).

Это некоммерческий и неофициальный форк: проект не аффилирован с Frontier Station, Space Wizards Federation и разработчиками исходных игр. Исходники OBSCUR: <https://github.com/LemixXx/OBSCUR-Frontier-SS14>.

## Ссылки

- Исходный код OBSCUR: <https://github.com/LemixXx/OBSCUR-Frontier-SS14>
- Голосовой прокси (отдельный репозиторий): <https://github.com/LemixXx/voice-proxy-ss14>
- Апстрим: [Frontier Station 14](https://github.com/new-frontiers-14/frontier-station-14)
- Базовая игра: [Space Station 14](https://github.com/space-wizards/space-station-14) (через Steam)

## Наши изменения

Полный реестр собственного вклада OBSCUR (подсистемы, пути, порты сторонних форков, правила документирования изменений) — в [CONTRIBUTIONS.md](CONTRIBUTIONS.md). Кратко:

- **Русская локализация по умолчанию** (`Resources/Locale/ru-RU/`, культура по умолчанию `ru-RU`, fallback `en-US`), включая `Resources/ServerInfo`; часть переводов — из сообществ-переводчиков с атрибуциями (см. `Resources/Locale/ru-RU/ATTRIBUTION.txt`).
- **Голосовая подсистема**: проксимити-чат через внешний голосовой прокси — `Content.Shared/_NF/Voice`, `Content.Server/_NF/Voice/` (`VoiceServerSystem.cs`, TTS, голосовая рация PDA), `Content.Client/_NF/Voice` (оверлей говорящего, вкладка Options → Voice, TTS-плеер). Сам прокси — отдельный репозиторий <https://github.com/LemixXx/voice-proxy-ss14>; протокол и API описаны в его README.
- **Autodoc** — автоматическая хирургическая машина: `Content.Shared/_NF/Autodoc`, `Content.Server/_NF/Autodoc`, `Content.Client/_NF/Autodoc`, прототип `Resources/Prototypes/_NF/Entities/Structures/Machines/autodoc.yml`.
- **HUD лобби и редактор персонажа** — переработанное лобби и редактор персонажа с экономикой навыков: `Content.Client/Lobby/`, локализация `_NF/lobby/hud-*.ftl`.
- **Late-join пикер** — адаптации окна выбора станции/вакансий: `Content.Client/_NF/LateJoin/`.
- **Тактический HUD шаттлов** — консоль пилота v2, NAV-радар и MAP сектора, экран стыковки, серверный снимок `HudState`: `Content.Client/Shuttles/UI/` (`ShuttleHudStyle.cs`, `ShuttleNavControl.HudRadar.cs`, `ShuttleMapControl.Hud.cs` и др.), `Content.Server/Shuttles/Systems/ShuttleConsoleSystem.Hud.cs`, `Content.Shared/Shuttles/BUIStates/ShuttleHudState.cs`, `Content.Client/_NF/Shuttles/`.
- **Автопилот шаттла** — точка назначения и виртуальный пилот из консоли NAV: `Content.Server/Shuttles/Systems/AutopilotSystem.cs`, `Content.Shared/Shuttles/Systems/AutopilotSteering.cs`.
- **Bluespace drive (BSS)** — FTL-прыжок пилотируемого шаттла только с заякоренным запитанным приводом: `Content.Server/Shuttles/Systems/BluespaceDriveSystem.cs`, прототипы `Resources/Prototypes/_NF/Entities/Structures/Shuttles/bluespace_drive.yml`.
- **Персистентность шаттлов игрока** — сохранение шаттлов между раундами/рестартами в БД: `Content.Server/_NF/Persistence/`, `Content.Shared/_NF/Persistence/`.
- **Банковские ячейки хранения** — персистентное предметное хранилище поверх банка Frontier: `Content.Server/_NF/Bank/BankSystem.Storage.cs`, `BankStorageCommands.cs`.
- **Подписки сайта и donor-uplink** — синхронизация донорских групп с сайта (cloddd) и меню донорских покупок: `Content.*/_NF/Subscriptions`, `Content.*/_NF/DonorUplink`, `Resources/Prototypes/_NF/Subscriptions/groups.yml`.
- **Капча логина и защита от флуда подключений** — порт Monolith-DS (`_LuaM`), адаптирован и включён в пресете сервера: `Content.Server/_LuaM/Captcha/`, секция `[luam]` в `Resources/ConfigPresets/_NF/frontier.toml`.
- **Брендинг и конфигурация** — логотип/имя сервера OBSCUR, отключённый votekick, dev-пресет голоса: `Resources/Textures/Logo/logo.svg`, `Resources/manifest.yml`, `Resources/ConfigPresets/_NF/frontier.toml`.
- **Порты чужих подсистем** с сохранением атрибуций (не собственный вклад OBSCUR, см. раздел «Порты сторонних форков» в [CONTRIBUTIONS.md](CONTRIBUTIONS.md) и таблицу в [LEGAL.md](LEGAL.md)): `_LuaM` / `_Mono` / `_WG` / `_CE` (Monolith-DS, Wolfgate), `_Crescent` (Hullrot), а также баланс/контент Frontier.
- Правки в файлах апстрима помечаются комментариями `OBSCUR:` / `OBSCUR port:` / `OBSCUR adaptation:` (см. «Changes to upstream files» в [CONTRIBUTING.md](CONTRIBUTING.md)).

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
