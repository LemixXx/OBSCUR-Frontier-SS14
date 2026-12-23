# Russian localization. Portions adapted from Frontier en-US and community ru-RU translations:
# Corvax/Syndicate (MIT), Forge Station, Sector Frontier 14, Monolith-DS (AGPL 3.0); see LEGAL.md and ATTRIBUTION.txt.

cmd-delayroundend-desc = Останавливает таймер окончания раунда, когда эвакуационный шаттл покидает гиперпространство.

cmd-delayroundend-help = Использование: delayroundend

emergency-shuttle-command-round-yes = Раунд продлён.

emergency-shuttle-command-round-no = Невозможно продлить окончание раунда.

cmd-dockemergencyshuttle-desc = Вызывает спасательный шаттл и пристыковывает его к станции... если это возможно.

cmd-dockemergencyshuttle-help = Использование: dockemergencyshuttle

cmd-launchemergencyshuttle-desc = Досрочно запускает эвакуационный шаттл, если это возможно.

cmd-launchemergencyshuttle-help = Использование: launchemergencyshuttle

emergency-shuttle-left = Эвакуационный шаттл покинул станцию. Расчётное время прибытия шаттла на станцию Центрального командования — { $transitTime } секунд.

emergency-shuttle-launch-time = Эвакуационный шаттл будет запущен через { $consoleAccumulator } секунд.

emergency-shuttle-docked = Эвакуационный шаттл пристыковался к станции { $location }, направление: { $direction }. Он улетит через { $time } секунд.{ $extended }

emergency-shuttle-good-luck = Эвакуационный шаттл не может найти станцию. Удачи.

emergency-shuttle-nearby = Эвакуационный шаттл не может найти подходящий стыковочный шлюз. Он дрейфует около станции, { $location }, направление: { $direction }. Он улетит через { $time } секунд.{ $extended }

emergency-shuttle-extended = { " " }Время до запуска было продлено в связи с непредвиденными обстоятельствами.

emergency-shuttle-console-no-early-launches = Досрочный запуск отключён

emergency-shuttle-console-auth-left = { $remaining } { $remaining ->
    [one] авторизация осталась
    [few] авторизации остались
    *[other] авторизаций осталось
} для досрочного запуска шаттла.

emergency-shuttle-console-auth-revoked = Авторизации на досрочный запуск шаттла отозваны, { $remaining } { $remaining ->
    [one] авторизация необходима
    [few] авторизации необходимы
    *[other] авторизаций необходимо
}.

emergency-shuttle-console-denied = Доступ запрещён

emergency-shuttle-console-window-title = Консоль эвакуационного шаттла

emergency-shuttle-ui-engines = ДВИГАТЕЛИ:

emergency-shuttle-ui-idle = Простой

emergency-shuttle-ui-repeal-all = Отменить все

emergency-shuttle-ui-early-authorize = Разрешение на досрочный запуск

emergency-shuttle-ui-authorize = АВТОРИЗАЦИЯ

emergency-shuttle-ui-repeal = ОТМЕНА

emergency-shuttle-ui-authorizations = Авторизации

emergency-shuttle-ui-remaining = Осталось: { $remaining }

map-name-centcomm = Центральное командование

map-name-terminal = Терминал прибытия

