# Russian localization. Portions adapted from Frontier en-US and community ru-RU translations:
# Corvax/Syndicate (MIT), Forge Station, Sector Frontier 14, Monolith-DS (AGPL 3.0); see LEGAL.md and ATTRIBUTION.txt.

discord-watchlist-connection-header =
    { $players } { $players ->
        [one] игрок в списке наблюдения подключился
        [few] игрока в списке наблюдения поключились
        *[other] игроков в списке наблюдения подключились
    } к { $serverName }

discord-watchlist-connection-entry = - { $playerName } с сообщением "{ $message }"{ $expiry ->
    [0] { "" }
    *[other] { " " }(истекает <t:{ $expiry }:R>)
}{ $otherWatchlists ->
    [0] { "" }
    [one] { " " }и ещё { $otherWatchlists } наблюдением
    [few] { " " }и ещё { $otherWatchlists } наблюдения
    *[other] { " " }и ещё { $otherWatchlists } наблюдений
}

