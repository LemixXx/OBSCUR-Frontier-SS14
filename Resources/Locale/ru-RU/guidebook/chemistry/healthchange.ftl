# Russian localization. Portions adapted from Frontier en-US and community ru-RU translations:
# Corvax/Syndicate (MIT), Forge Station, Sector Frontier 14, Monolith-DS (AGPL 3.0); see LEGAL.md and ATTRIBUTION.txt.

health-change-display =
    { $deltasign ->
        [-1] [color=green]{ NATURALFIXED($amount, 2) }[/color] ед. { $kind }
        *[1] [color=red]{ NATURALFIXED($amount, 2) }[/color] ед. { $kind }
    }

