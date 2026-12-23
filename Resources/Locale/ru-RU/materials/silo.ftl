# Russian localization. Portions adapted from Frontier en-US and community ru-RU translations:
# Corvax/Syndicate (MIT), Forge Station, Sector Frontier 14, Monolith-DS (AGPL 3.0); see LEGAL.md and ATTRIBUTION.txt.

ore-silo-ui-title = Хранилище материалов

ore-silo-ui-label-clients = Машины

ore-silo-ui-label-mats = Материалы

ore-silo-ui-itemlist-entry = { $linked ->
    [true] { "[Связано] " }
    *[False] { "" }
} { $name } ({ $beacon }) { $inRange ->
    [true] { "" }
    *[false] (Вне зоны доступа)
}

