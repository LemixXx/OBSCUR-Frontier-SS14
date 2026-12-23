armor-plate-break = Ваша пластина ({$plateName}) разбилась!
armor-plate-examine-with-plate = Установлена пластина [color=yellow]{$plateName}[/color]. Прочность: [color={$durabilityColor}]{$percent}%[/color]
armor-plate-examine-with-plate-simple = Установлена пластина [color=yellow]{$plateName}[/color].
armor-plate-examine-no-plate = Бронепластина не установлена.
armor-plate-examine-no-storage = Нет отсека для бронепластин.

armor-plate-examinable-verb-text = Характеристики пластины
armor-plate-examinable-verb-message = Осмотреть защитные свойства и прочность.

armor-plate-attributes-examine = Эта бронепластина:
armor-plate-initial-durability = Рассчитана на [color=yellow]{ $durability }[/color] стандартных единиц урона.

armor-plate-item-durability = Прочность: [color={$durabilityColor}]{$percent}%[/color]

armor-plate-gait-speed = скорость
armor-plate-gait-walk = скорость ходьбы
armor-plate-gait-sprint = скорость бега

armor-plate-speed-display =
    { $stringClause ->
         [1] Увеличивает вашу {$gait} на [color=yellow]{$speedPercent}%[/color].
         [-1] Уменьшает вашу {$gait} на [color=yellow]{$speedPercent}%[/color].
        *[other] Такой модификатор скорости быть не должен!
    }

armor-plate-ratios-display =
    { $stringClause ->
        [1] [color=cyan]Поглощает[/color] [color=yellow]{$ratioPercent}%[/color] [color=yellow]{$dmgType}[/color]
        [-1] [color=fuchsia]Усиливает[/color] [color=yellow]{$dmgType}[/color] на [color=yellow]{$ratioPercent}%[/color]
        [0] Не влияет на [color=yellow]{$dmgType}[/color]
       *[other] {$dmgType} не должен иметь такой коэффициент поглощения!
    }

armor-plate-multiplier-display = и снимает [color=yellow]{$multiplier}%[/color] от исходного урона с прочности.
armor-plate-multiplier-none = и не повреждает пластину.

armor-plate-stamina-source-absorb = [color=cyan]Поглощённого[/color]
armor-plate-stamina-concat = и
armor-plate-stamina-source-amplified = [color=fuchsia]Усиленного[/color]
armor-plate-stamina-source-raw = [color=red]Всего входящего[/color]
armor-plate-stamina-value = Наносит [color=yellow]{$multiplier}%[/color] от {$sources} урона по выносливости.
