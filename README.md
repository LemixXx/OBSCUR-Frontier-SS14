# OBSCUR

OBSCUR — русскоязычный сервер Space Station 14: форк [Frontier Station 14](https://github.com/new-frontiers-14/frontier-station-14) (сам форк [Space Station 14](https://github.com/space-wizards/space-station-14)) на движке [Robust Toolbox](https://github.com/space-wizards/RobustToolbox) (C#).

Это некоммерческий и неофициальный форк: проект не аффилирован с Frontier Station, Space Wizards Federation и разработчиками исходных игр. Исходники OBSCUR: <https://github.com/LemixXx/OBSCUR-Frontier-SS14>.

## Ссылки

- Исходный код OBSCUR: <https://github.com/LemixXx/OBSCUR-Frontier-SS14>
- Голосовой прокси (отдельный репозиторий): <https://github.com/LemixXx/voice-proxy-ss14>
- Апстрим: [Frontier Station 14](https://github.com/new-frontiers-14/frontier-station-14)
- Базовая игра: [Space Station 14](https://github.com/space-wizards/space-station-14) (через Steam)

## Наши изменения

- **Русская локализация по умолчанию** (`Resources/Locale/ru-RU/`, культура по умолчанию `ru-RU`, fallback `en-US`), включая `Resources/ServerInfo`.
- **Голосовая подсистема**: проксимити-чат через внешний голосовой прокси — `Content.Shared/_NF/Voice`, `Content.Server/_NF/Voice/VoiceServerSystem.cs`, `Content.Client/_NF/Voice` (оверлей говорящего, вкладка Options → Voice). Протокол и API описаны в репозитории voice-proxy.
- **Порты чужих подсистем** с сохранением атрибуций: `_LuaM` / `_Mono` / `_WG` / `_CE` (Monolith-DS, Wolfgate), `_Crescent` (Hullrot), а также баланс/контент Frontier.
- Правки в файлах апстрима помечаются комментариями `OBSCUR:` / `OBSCUR port:` / `OBSCUR adaptation:` (см. «Changes to upstream files» в [CONTRIBUTING.md](https://github.com/new-frontiers-14/frontier-station-14/blob/master/CONTRIBUTING.md)).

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
