# R5. Производство-обход и конкретный предмет в Bannerlord 1.5.7

Рубеж R5 плана первой экономической цепочки. Документ относится к плану
[first_economic_chain.md](first_economic_chain.md) (общая цепочка
`docs/works/first_economic_chain.md`).

Дата: 2026-12-19. Исследовательский рубеж R5 плана реализации
[first_economic_chain.md](first_economic_chain.md). Статус: **статический
анализ**; игра не запускалась, кампания не симулировалась.

## 1. Источники

| Файл | SHA-256 |
| --- | --- |
| `bin/Win64_Shipping_Client/TaleWorlds.CampaignSystem.dll` | `D7E5C67A04EF83964C882FDA2A1F20F0E2AFAF2BFE31345ED31D1061C495D462` |
| `bin/Win64_Shipping_Client/TaleWorlds.Core.dll` | `CAE7BC303C46C3A9489C6C34F8DA2C05F72A430C81E218664E2C9771E7DB10EC` |

Токены ниже относятся к этим сборкам; декомпиляция через dnSpy MCP.
Ранние основания — [предпроверка](../research/first_economic_chain_preflight_1.5.7.md)
и [исследование событий мира](../research/economy_world_events_research.md) §7.
Данные мастерских — `Modules/SandBox/ModuleData/spworkshops.xml`,
`Modules/Native/ModuleData/item_modifiers_groups.xml`,
`Modules/SandBoxCore/ModuleData/items/weapons.xml` той же установки.

Все методы — `TaleWorlds.CampaignSystem`, если не указано иное.

## 2. Как устроен ежедневный производственный цикл

Порядок вызова подтверждён `find_callers` и декомпиляцией:

```text
Campaign.Tick (0x060002E5)
  └─ CampaignPeriodicEventManager.TickPeriodicEvents (0x06000871)
       └─ PeriodicDailyTick (0x06000876)
            └─ _dailyTickTownTicker.PeriodicTickSome
                 └─ CampaignEventDispatcher.DailyTickTown
                      └─ WorkshopsCampaignBehavior.DailyTickTown (0x06004A8D)
                           └─ для каждого Workshop города:
                                RunTownWorkshop (0x06004AC8)   // если !town.InRebelliousState
                                HandleDailyExpense (0x06004ABE)
```

`RunTownWorkshop(Town, Workshop)` (`0x06004AC8`) для каждого `Production`
накопленного рецепта прибавляет эффективную скорость
(`WorkshopModel.GetEffectiveConversionSpeedOfProduction`, `0x06001BBB`)
к `Workshop.GetProductionProgress(i)` (`0x06003B49`) и, пока прогресс ≥ 1,
в цикле `while` вызывает один из двух обработчиков:

- `TickOneProductionCycleForPlayerWorkshop` (`0x06004AA1`) — если
  `workshop.Owner == Hero.MainHero`;
- `TickOneProductionCycleForNotableWorkshop` (`0x06004AA6`) — иначе.

После каждого цикла прогресс уменьшается на 1 и сохраняется через
`Workshop.SetProgress(i, num)` (`0x06003B46`). Единственный вызывающий
`GetProductionProgress`/`SetProgress` — `RunTownWorkshop` (проверено).

**Вывод:** один дневной тик может выполнить несколько циклов одного рецепта
(пока накопленного прогресса ≥ 1). Каждый цикл — отдельный полный проход
«выбор выходов → проверка экономики → расход → выпуск». Патч должен
покрывать каждый такой проход, а не только первый.

### 2.1. Внутренний порядок одного цикла

Однако бы он ни выглядел, последовательность внутри обоих обработчиков
идентична по смыслу:

```text
1. DetermineItemRosterHasSufficientInputs (0x06004AAE)  // ЧТЕНИЕ сырья
2. GetItemsToProduce (0x06004AAA)                        // ВЫБОР конкретных предметов
3. CanPlayerWorkshopProduceThisCycle / CanNotable...      // ПРОВЕРКА экономики
4. ConsumeInputFromTownMarket (0x06004AAC)               // СПИСАНИЕ сырья  <-- необратимо
   или ConsumeInputFromWarehouse (0x06004AA3)
5. ProduceAnOutputToTown (0x06004AAB)                    // ВЫДАЧА готового
   или ProduceAnOutputToWarehouse (0x06004AA2)
```

Ключевой факт для R5: **выбор конкретных предметов (шаг 2) происходит
до списания сырья (шаг 4)**. Это и есть узкая точка исключения
тестового выхода до необратимого расхода.

## 3. Обычные и скрытые рецепты выбранного города

### 3.1. Источник рецептов

`WorkshopType.Deserialize` (`0x06003B6C`) читает `spworkshops.xml`; типы
регистрируются `Campaign.OnRegisterTypes` (`0x0600032D`,
`RegisterType<WorkshopType>("WorkshopType", "WorkshopTypes", 26U, ...)`),
загружаются `SandBoxManager.InitializeSandboxXMLs` (`0x060013B9`,
`LoadXML("WorkshopTypes", false)`). recipe хранится в
`WorkshopType.Productions` (`MBReadOnlyList<WorkshopType.Production>`);
каждый `Production` — это `Inputs`/`Outputs` как
`MBReadOnlyList<ValueTuple<ItemCategory, int>>` и `ConversionSpeed`
(`WorkshopType/Production`, `0x020007C4`). Выход — **категория**, не
конкретный предмет (см. §4).

### 3.2. Скрытый тип `artisans`

В `spworkshops.xml:3–394` тип `artisans` имеет `isHidden="true"`.
Он инициализируется отдельно от обычных лавок:

- `BuildWorkshopsAtGameStart` (`0x06004AC5`) для каждого города вызывает
  `BuildArtisanWorkshop` (`0x06004AC6`): находит notables-артизана
  (`town.Settlement.Notables.FirstOrDefault(IsArtisan)`, иначе любой
  notable) и вызывает `town.Workshops[0].InitializeWorkshop(hero,
  WorkshopType.Find("artisans"))` (`0x06003B6D` → `MBObjectManager.GetObject`).
- Остальные слоты `Workshops[1..3]` заполняются
  `BuildWorkshopForHeroAtGameStart` (`0x06004AC2`) через
  `DecideBestWorkshopType` (`0x06004AC3`), который **исключает** `IsHidden`
  типы из выбора (`!workshopType.IsHidden`).

Следствия:

- в **каждом** городе есть скрытый `artisans` в `Workshops[0]`, если найден
  владелец; он производит реально и тратит сырьё, несмотря на `isHidden`;
- `isHidden` влияет только на: пропуск дневной платы
  (`HandleDailyExpense` `0x06004ABE` выходит при `IsHidden`), расчёт
  economy-порога (`CanPlayer...`/`CanNotable...` не добавляют
  `200/conversionSpeed` для скрытых) и исключение из автовыбора типа;
- `artisans` имеет собственные рецепты с входом `iron` и выходом
  `ItemCategory.melee_weapons_2` (`spworkshops.xml:152–162`), а также
  `melee_weapons` без входа, одежду/броню без входа, мясо/шкуры и т.д.

**Вывод:** отсутствие видимой кузни `smithy` не означает отсутствие
производства оружия — скрытый `artisans` в `Workshops[0]` может выдать
тестовый меч из категории `melee_weapons_2`. Обход реален и через него.

### 3.3. Обычный тип `smithy`

`spworkshops.xml:782–898`: тип `smithy` (не скрыт) имеет рецепты
`iron → melee_weapons`, `iron → melee_weapons_2`, `iron → melee_weapons_3`,
... , `iron → tools`, `iron → medium/heavy/ultra_armor`. Выход
`melee_weapons_2` с входом `iron` — прямой конкурент тестового рецепта.
Конкретный набор `WorkshopType` в выбранном городе определяется в рантайме
(`DecideBestWorkshopType` случайна по плотности входов), поэтому наличие
`smithy` с `melee_weapons_2` в конкретном городе — остаток игровой проверки.

### 3.4. Где ещё может появиться тестовый меч

Категория `melee_weapons_2` присутствует в `spworkshops.xml` у типов
`artisans` (строка 160) и `smithy` (строка 817). У `wood_WorkshopType`
только `ranged_weapons_*`/`shield_*`. Значит статически possíveis два
ванильных источника test-меча в выбранном городе: скрытый `artisans`
и обычный `smithy`. Прочие поселения/производства вне охвата — отдельный
аудит (вне защиты по п. 16.3 плана).

## 4. Выбор конкретного предмета из выходной категории

Выход рецепта — `ItemCategory`, а не `ItemObject`. Конкретный предмет
выбирается так:

```text
GetItemsToProduce(production, workshop, out income)  (0x06004AAA)
  └─ для каждой пары (category, count) в production.Outputs:
       для count раз: GetRandomItem(category, workshop.Settlement.Town)  (0x06004ABA)
         └─ GetRandomItemAux(category, town)   (0x06004ABB)
              └─ _itemsInCategory[category]  // предварительный пул
              └─ фильтр IsItemPreferredForTown(item, town)  (0x06004AAD)
              └─ вес = 1 / (max(100, item.Value) + 100)
              └─ MBRandom.ChooseWeighted (TaleWorlds.Core, 0x060096D)
              └─ модификатор: ItemModifierGroup.GetRandomItemModifierProductionScoreBased (Core 0x600038A)
         └─ если результат пуст — повтор GetRandomItemAux(category, null)  //Любая культура
       income += town.GetItemPrice(randomItem, null, true)
```

Свойства пула и выбора:

- `_itemsInCategory` строится `FillItemsInAllCategories` (`0x06004AB6`)
  один раз при новой игре (`OnNewGameCreatedPartialFollowUp`, `0x06004A86`,
  шаг `i == 10`) и при загрузке (`OnGameLoaded`, `0x06004A88`). Берётся
  `Game.Current.ObjectManager.GetObjectTypeList<ItemObject>()`; в пул
  попадают только `IsProducable` (`0x06004AB7`):
  `!MultiplayerItem && !NotMerchandise && !IsCraftedByPlayer`.
  У `simple_sabre_sword_t2` (`CraftedItem` без `is_merchandise`,
  `multiplayer_item` и ковки игроком) все три условия истинны →
  **предмет входит в пул** категории.
- Категория предмета вычисляется `DefaultItemCategorySelector.GetItemCategoryForItem`
  (`TaleWorlds.Core`, `0x06006AC`) по `PrimaryWeapon` и `Tier`:
  melee-оружие Tier2 → `DefaultItemCategories.MeleeWeapons2`
  (`melee_weapons_2`). `ItemObject.get_Tier` (`Core 0x060003DC`) —
  `clamp(round(Tierf),0,6)-1`; `Tierf` для crafted-оружия —
  `DefaultItemValueModel.CalculateWeaponTier` (`Core 0x06006B1`), смесь
  тира частей и боевых характеристик. Для `simple_sabre_sword_t2`
  (части `khuzait_*` tier 2) ожидаемый класс 2 → категория
  `melee_weapons_2`; фактический `Tier`/категория — остаток runtime-проверки.
- `IsItemPreferredForTown` (`0x06004AAD`): предмет preferring, если
  `item.Culture == null || StringId == "neutral_culture" ||
  Culture == town.Culture`. `simple_sabre_sword_t2` имеет
  `Culture.khuzait`, поэтому в не- Khuzait городе он **не** проходит
  town-фильтр, но `GetRandomItem` при пустом результате повторяет выбор
  с `townComponent = null` — то есть **любой** предмет категории, включая
  khuzait-меч, может быть выбран в любом городе через culture-fallback.
- Модификатор выбирается `ItemModifierGroup.GetRandomItemModifier(false)`
  (`Core 0x600038B`) по весам `ProductionDropScore`; для группы `sword`
  `no_modifier_production_score="75"`
  (`item_modifiers_groups.xml`), у модификаторов `production_drop_score`
  1–15 → модификатор чаще всего отсутствует, но **не гарантированно**.
  План требует «без создаваемого модом улучшенного модификатора» —
  ванильный случайный модификатор допустим, но учёт должен хранить
  точную пару предмет/модификатор.

**Вывод:** единственный источник выпущенных `EquipmentElement` для обоих
путей (player и notable) — `GetItemsToProduce` (`0x06004AAA`). Он
вызывается из `TickOneProductionCycleForPlayerWorkshop` и
`TickOneProductionCycleForNotableWorkshop` (проверено `find_callers`),
до списания сырья.

## 5. Узкая точка исключения тестового выхода до расхода

Требуемое поведение (п. 16.1–16.2 плана): в активном сценарии и выбранном
городе не выпускать именно `simple_sabre_sword_t2` ванильной мастерской,
не трогая остальные предметы категории и остальные рецепты.

Проанализированные кандидаты:

| Точка | Токен | Почему подходит / не подходит |
| --- | --- | --- |
| `GetItemsToProduce` | `0x06004AAA` | **Лучшая.** Единственный сбор всех выпущенных `EquipmentElement` для player и notable; вызывается до `ConsumeInput`. Возвращает `List<EquipmentElement>` + `out income`. Постфикс-фильтр по `Item.StringId == "simple_sabre_sword_t2"` при `workshop.Settlement.Town == выбранный` и активном сценарии покрывает и town-preferred, и culture-fallback. |
| `GetRandomItem` | `0x06004ABA` | Узко, но возвращает один предмет; нельзя предсказать, выпадет ли запрещённый — фильтрация «на входе» невозможна без повтора выбора. |
| `GetRandomItemAux` | `0x06004ABB` | Возвращает пустой `EquipmentElement` при пустом списке → `GetItemsToProduce` сработает `Debug.FailedAssert("Workshop produces empty items")` и пропустит элемент. Нежелательный assert; покрывает только один вызов из двух (town/null). |
| `ConsumeInputFromTownMarket` / `ConsumeInputFromWarehouse` | `0x06004AAC` / `0x06004AA3` | **Слишком поздно.** Сырьё уже списывается здесь; исключение выхода после расхода даст несогласованный результат (сырьё потрачено, меча нет). Это точка «где входы уже списаны», а не точка исключения. |
| `ProduceAnOutputToTown` / `ProduceAnOutputToWarehouse` | `0x06004AAB` / `0x06004AA2` | demasiado поздно — выход уже добавляется в инвентарь. |

### 5.1. Поведение при полном исключении

Если после фильтрации список выпущенных предметов пуст (запрещённый был
единственным выходом рецепта), `income` остаётся/становится 0, и
economy-проверка **автоматически отменяет цикл до расхода сырья**:

- `CanPlayerWorkshopProduceThisCycle` (`0x06004AA4`):
  `num = IsHidden ? inputMaterialCost : inputMaterialCost + 200/conversionSpeed`;
  при `Campaign.Current.GameStarted && outputIncome(0) <= num` → `false`.
- `CanNotableWorkshopProduceThisCycle` (`0x06004AA7`):
  `!GameStarted || outputIncome(0) > num` → во время кампании `false`.

Значит «нет допустимых выходов → нет расхода» обеспечивается ванильной
проверкой экономики, если исключение сделано на шаге выбора (до шага 4).
Это и есть «согласованный результат» из п. 16.2 плана: выход не вырезается
после расхода, а цикл просто не выполняется.

**Ограничение:** `income` — `out`-параметр `GetItemsToProduce`. Если
фильтровать только список в постфиксе, не пересчитав `income`,
economy-проверка использует завышенный доход и может пропустить
невыгодный цикл с урезанным выпуском. Реализация обязана пересчитать
`income` по отфильтрованному списку (или фильтровать до подсчёта).

### 5.2. Граница охвата патча

Патч относится только к:

- активному корректному первому сценарию (иначе ваниль);
- `workshop.Settlement.Town` == выбранный город-получатель;
- конкретному `Item.StringId == "simple_sabre_sword_t2"`.

Не трогает: остальные предметы категории `melee_weapons_2`, остальные
рецепты `smithy`/`artisans` (мясо, шкуры, инструменты, одежда, броня,
дерево, ткань и т.д.), другие города, весь `artisans` целиком.
Причина локального запрета должна логироваться (п. 16.2).

### 5.3. Что патч НЕ закрывает (вне охвата R5)

- ковку игроком с расходом материалов (`CraftingCampaignBehavior`,
  `ItemObject.InitAsPlayerCraftedItem` — `IsCraftedByPlayer`, уже
  исключена из производственного пула `IsProducable`, но игрок может
  создать меч сам);
- начальные запасы новой кампании, импорт, покупки, трофеи;
- другие поселения и их мастерские;
- полный аудит происхождения каждого предмета мира.

Это соответствует п. 16.3 плана: защита не обещает уникальную историю
конкретного экземпляра меча.

## 6. Где входы уже списаны (необратимая точка)

Списание сырья происходит в шаге 4 цикла, **после** выбора выходов и
economy-проверки:

- `ConsumeInputFromTownMarket(ItemCategory, count, Town, Workshop,
  effectCapital)` (`0x06004AAC`): находит в `town.Owner.ItemRoster`
  элемент с нужной `ItemCategory`, при `GameStarted && effectCapital`
  переводит деньги `workshop → town` (`ChangeGold`), затем
  `itemRoster.AddToCounts(item, -count)` и событие `OnItemConsumed`.
  `Town.Owner` — `Settlement.Owner = OwnerClan.Leader`
  (`0x0600396B`); `ItemRoster` города — `Settlement.Party.ItemRoster`
  (`0x060039A4`).
- `ConsumeInputFromWarehouse(ItemCategory, count, Workshop)` (`0x06004AA3`):
  списывает из `GetWarehouseRoster(workshop.Settlement)` — отдельный
  складской `ItemRoster` мода/поведения, не рынок города.

Обе точки — после `GetItemsToProduce` и `CanXxxProduceThisCycle`.
Вывод для R5: **исключение тестового выхода должно быть сделано выше
этих методов** (на выборе, §5), иначе сырьё будет потрачено без
согласованного результата. Вырезание выхода на `ConsumeInput*` или
`ProduceAnOutput*` — нарушение п. 16.2 («нельзя вырезать выход после
расхода сырья без согласованного результата»).

Дополнительно: `DetermineItemRosterHasSufficientInputs` (`0x06004AAE`)
— только чтение (подсчёт стоимости и проверка достаточности), не
списание. Единственный вызывающий проверки достаточности перед расходом —
оба `TickOneProductionCycle*`.

## 7. Сохранение и загрузка связанных данных

- `WorkshopsCampaignBehavior.SyncData` (`0x06004A85`) сериализует
  `_warehouseRosterPerSettlement` (склады) и `_workshopData`
  (прогресс выходов в склад/город, доля склада).
- `Workshop` хранит `_productionProgress` (прогресс каждого рецепта),
  `Capital`, `LastRunCampaignTime`; `Town.AfterLoad` (`0x6003A7C`) вызывает
  `Workshop.AfterLoad` (`0x06003B47`), который нормализует длину
  `_productionProgress` под текущее число `Productions`.
- `WorkshopType` — объект `MBObjectBase` (реестр `WorkshopTypes`), рецепты
  не são saved per-workshop; при смене типа
  `ChangeWorkshopProduction` (`0x06003B43`) перезадаёт размер прогресса.
- Смена владельца/типа: `ChangeOwnerOfWorkshop` (`0x06003B42`),
  `ChangeProductionTypeOfWorkshopAction.Apply` (`0x6004D50`),
  `OnWorkshopOwnerChanged`/`OnWorkshopTypeChanged`
  (`0x06004A8C`/`0x06004A8B`) пересоздают `WorkshopData`.

**Вывод для R6/сохранения:** guard-патч на `GetItemsToProduce` не должен
вводить собственного сохраняемого состояния — он читает уже существующее
состояние сценария мода. Прогресс ванильных рецептов остаётся в
`Workshop._productionProgress` и сериализуется штатно.

## 8. Итог R5

Проверено статически:

- [x] Обычные и скрытые рецепты города: `artisans` (`isHidden`) всегда в
      `Workshops[0]` через `BuildArtisanWorkshop`; `smithy` и другие
      видимые типы — через `DecideBestWorkshopType` (скрытые исключены).
      Оба могут иметь выход `melee_weapons_2` с входом `iron`.
- [x] Выбор конкретного предмета: выход рецепта — `ItemCategory`;
      конкретный `ItemObject` выбирается `GetItemsToProduce` →
      `GetRandomItem` → `GetRandomItemAux` из пула `_itemsInCategory`
      с культурным фильтром и fallback на любую культуру; модификатор
      случаен (группа `sword`, вес «без модификатора» 75).
- [x] Узкая точка исключения — `GetItemsToProduce` (`0x06004AAA`):
      единственный сбор выпущенных предметов для player и notable,
      вызывается **до** списания сырья; покрывает town- и culture-выбор.
- [x] Где входы уже списаны — `ConsumeInputFromTownMarket` (`0x06004AAC`)
      и `ConsumeInputFromWarehouse` (`0x06004AA3`), после выбора и
      economy-проверки; исключение на этих точках дало бы расход без
      выхода. `DetermineItemRosterHasSufficientInputs` — только чтение.
- [x] Пустой список после фильтрации автоматически отменяет цикл до
      расхода через `CanPlayer/CanNotableWorkshopProduceThisCycle`
      (`outputIncome=0 ≤ порог`) — согласованный результат «нет выпуска →
      нет расхода»; но `income` (out-параметр) нужно пересчитывать.
- [x] Фильтр по конкретному `Item.StringId` не блокирует остальные выходы
      категории и не отключает весь `artisans`/`smithy`; граница охвата —
      активный сценарий + выбранный город.
- [x] `simple_sabre_sword_t2` входит в производственный пул
      (`IsProducable` истинно: не multiplayer, не `NotMerchandise`, не
      player-crafted); категория — ожидаемо `melee_weapons_2` по Tier2.

Остаток для игры (R6/приёмка):

- фактический набор `WorkshopType` в выбранном городе (есть ли `smithy`
  и `artisans` с recipe `melee_weapons_2`) и реальная частота выпадения
  `simple_sabre_sword_t2` с учётом cultural-fallback и весов;
- фактический `ItemObject.Tier`/`ItemCategory` `simple_sabre_sword_t2`
  в рантайме (статически ожидается 2/`melee_weapons_2`);
- round-trip сохранения `_productionProgress`/`_workshopData` через
  сохранение с активным guard-патчем;
- подтверждение, что postfix-фильтр `GetItemsToProduce` с пересчётом
  `income` не ломает остальные рецепты и не вызывает
  `Debug.FailedAssert` на пустых категориях.

Если фильтрация одной позиции потребует непропорционального вмешательства
(например, правки `_itemsInCategory` или transpiler `GetRandomItemAux` с
повтором выбора), следует остановиться на этом участке и обсудить меньший
охват, не подменяя критерий «нет бесплатного обхода» молчаливым пропуском.
