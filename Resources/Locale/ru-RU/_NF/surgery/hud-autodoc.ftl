# OBSCUR autodoc window HUD (redesign): new keys only, existing autodoc keys live in
# _NF/medical/surgery.ftl and are reused where possible.

ent-AutodocOpenUIAction = Открыть автодок
    .desc = Открыть панель управления автодоком.

autodoc-hud2-title = ■ АВТОДОК
autodoc-hud2-close = Закрыть окно автодока
autodoc-hud2-chip-ok = Питание есть · Пациент в кресле
autodoc-hud2-chip-no-power = Нет питания
autodoc-hud2-chip-no-patient = Пациент не в кресле
autodoc-hud2-power-yes = питание есть
autodoc-hud2-power-no = нет питания
autodoc-hud2-conscious-sleep = сон
autodoc-hud2-conscious-awake = бодрствует
autodoc-hud2-patient = ПАЦИЕНТ
autodoc-hud2-patient-place = КРЕСЛО АВТОДОКА
autodoc-hud2-patient-meta = { $species } · { $sex } · возраст: { $age }
autodoc-hud2-sex-male = Мужской
autodoc-hud2-sex-female = Женский
autodoc-hud2-sex-none = Без пола
autodoc-hud2-sex-unsexed = Бесполый
autodoc-hud2-no-patient-title = Пациент не в кресле
autodoc-hud2-no-patient-meta = Пристегните пациента к автодоку, чтобы увидеть операции.
autodoc-hud2-patient-chip = ● { $power } · Сознание: { $conscious }
autodoc-hud2-state = Состояние: { $state }
autodoc-hud2-state-idle = Простаивает
autodoc-hud2-operations = Операций: { $done }

autodoc-hud2-tab-organs = Органы части тела
autodoc-hud2-tab-implants = Импланты
autodoc-hud2-tab-journal = Журнал операций
autodoc-hud2-region-hint = Выбрана часть тела — нажмите на орган для операции
autodoc-hud2-implants-hint = Слоты имплантов и прочих органов пациента
autodoc-hud2-journal-hint = Последние действия машины
autodoc-hud2-journal-empty = Журнал пуст. Запущенные операции появятся здесь.
autodoc-hud2-no-implants = У пациента нет слотов имплантов.
autodoc-hud2-organs-other = Прочие органы и импланты

autodoc-hud2-organ-health = Состояние: { $health }%
autodoc-hud2-organ-present = Орган установлен
autodoc-hud2-organ-empty-sub = Пустой слот — нет органа
autodoc-hud2-extract-hint = Извлечь { $organ } во внутреннее хранилище
autodoc-hud2-implant-hint = Вживить { $organ } из внутреннего хранилища
autodoc-hud2-implant-selected = Вживить выбранное: { $item }

autodoc-hud2-reason-busy = Идёт операция — дождитесь её окончания или остановите.
autodoc-hud2-reason-no-patient = Нет пациента: пристегните пациента к автодоку.
autodoc-hud2-reason-no-power = Нет питания у автодока.
autodoc-hud2-reason-op-unavailable = Эта операция сейчас недоступна.
autodoc-hud2-reason-no-compatible = Во внутреннем хранилище нет подходящего органа для этого слота.
autodoc-hud2-reason-no-organ-storage = Во внутреннем хранилище нет органов: положите орган в автодок (клик машиной с предметом в руке) или извлеките его из пациента.
autodoc-hud2-reason-no-slot = Нет свободной подходящей части тела или слота для этого предмета.

autodoc-hud2-storage = ВНУТРЕННЕЕ ХРАНИЛИЩЕ
autodoc-hud2-storage-empty-title = Хранилище пусто
autodoc-hud2-storage-empty-explain = Извлечённые органы и импланты появятся здесь — их можно установить обратно или забрать. Чтобы положить предмет: кликните автодок с ним в руке.
autodoc-hud2-store-held = Положить предмет из руки
autodoc-hud2-store-held-hint = Положить предмет из активной руки во внутреннее хранилище. Принимаются только органы и части тела (не мозги).
autodoc-hud2-install = Установить
autodoc-hud2-take = Забрать
autodoc-hud2-take-hint = Забрать { $item } из хранилища (упадёт рядом с автодоком)
autodoc-hud2-kind-organ = орган
autodoc-hud2-kind-part = часть тела
autodoc-hud2-kind-item = предмет
autodoc-hud2-kind-arm = рука
autodoc-hud2-kind-hand = кисть
autodoc-hud2-kind-leg = нога
autodoc-hud2-kind-foot = стопа
autodoc-hud2-kind-head = голова
autodoc-hud2-kind-torso = туловище
autodoc-hud2-side-left = левая
autodoc-hud2-side-right = правая
autodoc-hud2-kind-part-side = { $side } { $kind }
autodoc-hud2-storage-item-health = { $kind } · состояние: { $health }%

autodoc-hud2-right-hint = Подсказка: клик по конечности — выбор для ампутации/протеза; клик по туловищу или голове — органы.

autodoc-hud2-progress-running = ВЫПОЛНЕНИЕ: { $operation }
autodoc-hud2-progress-selected = ВЫБРАНО: { $operation } — нажмите «Старт»
autodoc-hud2-progress-waiting = ОЖИДАНИЕ — ВЫБЕРИТЕ ОПЕРАЦИЮ
autodoc-hud2-step-idle = Шаг: — · Время: —
autodoc-hud2-step-info = Шаг: { $current }/{ $total } · { $step } · Время: ~{ $time } с
autodoc-hud2-start = Старт
autodoc-hud2-start-ready = Запустить операцию: { $operation }
autodoc-hud2-start-reason-active = Операция уже выполняется.
autodoc-hud2-start-reason-no-patient = Нет пациента: пристегните пациента к автодоку.
autodoc-hud2-start-reason-no-power = Нет питания у автодока.
autodoc-hud2-start-reason-no-operation = Сначала выберите операцию: кликните орган, конечность на схеме или «Установить» в хранилище.
autodoc-hud2-stop-hint = Остановить текущую операцию
autodoc-hud2-stop-disabled = Сейчас нет выполняющейся операции.

autodoc-hud2-footer-hints = ЛКМ — выбрать часть тела / операцию · Колесо — прокрутка списка · Enter — подтвердить · Esc — закрыть
autodoc-hud2-footer-version = OBSCUR · Автодок v0.08n

autodoc-hud2-diagram-no-patient = Пациент не в кресле
autodoc-hud2-diagram-legend = часть тела · ампутирована/заменена
autodoc-hud2-diagram-hint = Клик по части тела выбирает операцию для неё.
autodoc-hud2-part-missing-label = { $part } — отсутствует
autodoc-hud2-pending-selected = Выбрано: { $operation }
autodoc-hud2-extra-parts = Прочие части тела
autodoc-hud2-amputate-select = Выбрать для ампутации: { $part }

autodoc-hud2-popup-nothing-held = Возьмите орган или часть тела в активную руку, чтобы положить её в хранилище.
autodoc-hud2-popup-stored = Положено во внутреннее хранилище: { $item }.
autodoc-hud2-popup-brain-refused = Мозг нельзя класть во внутреннее хранилище: разум следует за мозгом. Поместите мозг в MMI или вживите в новое тело.
autodoc-hud2-popup-not-storable = Сюда можно класть только органы и части тела.
autodoc-hud2-popup-no-storage = У этого автодока нет внутреннего хранилища.
autodoc-hud2-popup-storage-full = Внутреннее хранилище автодока переполнено.
autodoc-hud2-popup-not-held = Предмет не находится у вас в руке.

autodoc-hud2-log-started = Запущена операция: { $operation }
autodoc-hud2-log-done = Завершено: { $operation }
autodoc-hud2-log-aborted = Прервано: { $operation }
autodoc-hud2-log-stored = В хранилище положено: { $item }
autodoc-hud2-log-ejected = Из хранилища забрано: { $item }
autodoc-hud2-log-last = Журнал: { $line }
