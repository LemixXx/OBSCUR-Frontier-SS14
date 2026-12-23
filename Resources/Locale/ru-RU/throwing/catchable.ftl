# Russian localization. Portions adapted from Frontier en-US and community ru-RU translations:
# Corvax/Syndicate (MIT), Forge Station, Sector Frontier 14, Monolith-DS (AGPL 3.0); see LEGAL.md and ATTRIBUTION.txt.

catchable-component-success-self = Вы поймали { $item }!

catchable-component-success-others = { CAPITALIZE($catcher) } { GENDER($catcher) ->
    [male] поймал
    [female] поймала
    [epicene] поймало
    *[neuter] поймали
} { $item }!

catchable-component-fail-self = Вы не поймали { $item }!

catchable-component-fail-others = { CAPITALIZE($catcher) } не { GENDER($catcher) ->
    [male] поймал
    [female] поймала
    [epicene] поймало
    *[neuter] поймали
} { $item }!

