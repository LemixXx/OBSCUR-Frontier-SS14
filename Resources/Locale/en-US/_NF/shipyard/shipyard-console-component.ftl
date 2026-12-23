## UI
shipyard-console-invalid-vessel = Cannot purchase vessel: {$vessel}
shipyard-console-invalid-atmosphere = Cannot supply atmosphere: {$atmosphere}
shipyard-console-menu-title = Shipyard Menu
shipyard-console-menu-listing-free = Free
shipyard-console-docking = {$owner} shuttle {$vessel} en route.
shipyard-console-leaving = {$owner} shuttle {$vessel} sold by {$player}.
shipyard-console-docking-secret = Unregistered vessel detected entering your sector.
shipyard-console-leaving-secret = Unregistered vessel detected leaving your sector.
shipyard-commands-purchase-desc = Spawns and FTL docks a specified shuttle from a grid file.
shipyard-commands-purchase-atmos-hint = atmosphere prototype
shipyard-console-no-idcard = Insert ID card.
shipyard-console-already-deeded = ID card already has a Deed.
shipyard-console-invalid-station = Not a valid station.
shipyard-console-no-bank = No bank account found.
shipyard-console-no-deed = No ship deed found.
shipyard-console-sale-reqs = Ship must be docked and all crew disembarked.
shipyard-console-sale-not-docked = Ship must be docked.
shipyard-console-sale-organic-aboard = All crew must disembark. {$name} is still aboard.
# This error message is bad, but if it happens, something awful's happened.
shipyard-console-sale-invalid-ship = Ship is invalid and cannot be sold.
shipyard-console-sale-unknown-reason = Ship cannot be sold: {reason}
shipyard-console-no-idcard-helper-line1 = Insert ID card to buy or sell a ship.
shipyard-console-no-idcard-helper-line2 = Your ID card is in your PDA.
shipyard-console-deed-label = Registered Ship:
shipyard-console-appraisal-label = Shuttle Resale Value:{" "}
shipyard-console-dock-required = Select a docking port first.
shipyard-console-dock-unavailable = The shuttle does not fit at the selected docking port.
shipyard-console-purchase-failed = Purchase failed. Any payment has been refunded.
shipyard-console-no-voucher-redemptions = All voucher redemptions have been used.
shipyard-console-invalid-voucher-type = This voucher cannot be used at this console.
shipyard-console-borg-chip = Cyborg chips cannot be used to purchase a ship.

shipyard-console-contraband-onboard = Smuggled contraband detected onboard.
shipyard-console-station-resources = Vital station resources detected onboard.
shipyard-console-dangerous-materials = Dangerous materials detected onboard.
shipyard-console-cute-pets = Adorable pets detected onboard.
shipyard-console-fallback-prevent-sale = YML-class bugs detected onboard. Please file a bug report when possible.

shipyard-console-menu-size-label = Size:{" "}
shipyard-console-menu-class-label = Class:{" "}
shipyard-console-menu-engine-label = Engine:{" "}
shipyard-console-menu-sortby-label = Sort By:{" "}
shipyard-console-menu-atmos-label = Atmosphere:{" "}
shipyard-console-menu-atmos-default = Standard (79% N₂, 21% O₂ at 20°C)

shipyard-console-purchase-available = Purchase
shipyard-console-guidebook = Manual

# Keep these in enum order for ease of validation.
shipyard-console-category-All = All
shipyard-console-category-Micro = Micro
shipyard-console-category-Small = Small
shipyard-console-category-Medium = Medium
shipyard-console-category-Large = Large

shipyard-console-class-All = All
shipyard-console-class-Expedition = Expedition
shipyard-console-class-Scrapyard = Scrapyard
shipyard-console-class-Salvage = Salvage
shipyard-console-class-Science = Science
shipyard-console-class-Cargo = Cargo
shipyard-console-class-Chemistry = Chemistry
shipyard-console-class-Botany = Botany
shipyard-console-class-Engineering = Engineering
shipyard-console-class-Atmospherics = Atmospherics
shipyard-console-class-Medical = Medical
shipyard-console-class-Civilian = Civilian
shipyard-console-class-Kitchen = Kitchen
# Antag
shipyard-console-class-Syndicate = Syndicate
shipyard-console-class-Pirate = Pirate
# NFSD
shipyard-console-class-Capital = Capital
shipyard-console-class-Detainment = Detainment
shipyard-console-class-Detective = Detective
shipyard-console-class-Fighter = Fighter
shipyard-console-class-Patrol = Patrol
shipyard-console-class-Pursuit = Pursuit

shipyard-console-engine-All = All
shipyard-console-engine-AME = AME
shipyard-console-engine-TEG = TEG
shipyard-console-engine-Supermatter = Supermatter
shipyard-console-engine-Tesla = Tesla
shipyard-console-engine-Singularity = Singularity
shipyard-console-engine-Solar = Solar
shipyard-console-engine-RTG = RTG
shipyard-console-engine-APU = APU
shipyard-console-engine-Thermoelectric = Thermoelectric
shipyard-console-engine-Welding = Welding Fuel
shipyard-console-engine-Plasma = Plasma
shipyard-console-engine-Uranium = Uranium
shipyard-console-engine-Bananium = Bananium

shipyard-console-sortby-Name = Name
shipyard-console-sortby-Price = Price

## Shuttle parking console
shuttle-parking-menu-title = Shuttle Parking
shuttle-parking-status-no-id = Insert your ID card.
shuttle-parking-status-active = Your shuttle: {$name}
shuttle-parking-status-parked = Parked shuttle: {$name}
shuttle-parking-status-none = No shuttle is linked to this ID card.
shuttle-parking-park-button = Park shuttle
shuttle-parking-retrieve-button = Retrieve shuttle
shuttle-parking-menu-helper = Parking removes the shuttle from the sector. You can retrieve it later from any parking console.
shuttle-parking-no-idcard = Insert ID card.
shuttle-parking-no-deed = No ship deed found.
shuttle-parking-invalid-station = Not a valid station.
shuttle-parking-invalid-shuttle = Shuttle is invalid and cannot be parked.
shuttle-parking-not-docked = Shuttle must be docked to this station.
shuttle-parking-organic-aboard = All crew must disembark. {$name} is still aboard.
shuttle-parking-is-station = This is a station, not a shuttle. It cannot be parked.
shuttle-parking-already-parked = Shuttle {$name} is already parked.
shuttle-parking-already-parked-other = You already have a parked shuttle.
shuttle-parking-already-active = This ID card already has an active shuttle.
shuttle-parking-none-parked = No parked shuttle found.
shuttle-parking-file-missing = Parked shuttle data is missing. Please contact an administrator.
shuttle-parking-save-failed = Failed to park the shuttle. Please try again or contact an administrator.
shuttle-parking-load-failed = Failed to load the parked shuttle. Please try again or contact an administrator.
shuttle-parking-retrieve-failed = Failed to retrieve the shuttle. Please try again or contact an administrator.
shuttle-parking-dock-failed = The parked shuttle could not be docked to this station.
shuttle-parking-success = Shuttle {$name} has been parked.
shuttle-parking-retrieved = Shuttle {$name} has been retrieved.
shuttle-parking-not-owner = This is not your shuttle.
shuttle-parking-index-broken = Parking data is corrupted. Please contact an administrator.
shuttle-parking-record-missing = The parked shuttle record for this ID card was not found. Please contact an administrator.

shuttle-parking-dock-invalid = The selected docking port is unavailable for this shuttle.
