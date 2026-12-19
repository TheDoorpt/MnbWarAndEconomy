# R2. Подтверждённый найм и обходы повышения (Bannerlord 1.5.7)

Дата: 2026-12-19. Исследовательский рубеж R2 плана реализации
[first_economic_chain.md](first_economic_chain.md). Статус: **статический
анализ**; игра не запускалась, игровая проверка не выполнялась.

## 1. Источники

| Файл | SHA-256 |
| --- | --- |
| `bin/Win64_Shipping_Client/TaleWorlds.CampaignSystem.dll` | `D7E5C67A04EF83964C882FDA2A1F20F0E2AFAF2BFE31345ED31D1061C495D462` |
| `bin/Win64_Shipping_Client/TaleWorlds.CampaignSystem.ViewModelCollection.dll` | `4CBE024692CA9A3619A3B3C90CA6FA5772376B066A82327ABF5226B72F05268D` |
| `Modules/SandBoxCore/ModuleData/spnpccharacters.xml` (имперская пехота) | — |

Токены относятся к этим сборкам; декомпиляция через dnSpy MCP.
XML прочитан без изменений.

## 2. Обычный найм: два независимых пути

### 2.1. Окно отряда — найм из плена (RecruitPrisoner)

- Точка входа: кнопка найма у плённика в окне отряда
  `PartyCharacterVM.ExecuteRecruitTroop` (`ViewModelCollection`, `0x060002B9`)
  → `PartyVM.ExecuteRecruit` (`0x060003B2`).
- `ExecuteRecruit` проверяет `PartyScreenLogic.IsPrisonerRecruitable`
  (`CampaignSystem`, `0x06002DFF`-область: правая сторона, тип Prisoner,
  не герой, `RightRecruitableData[troop] > 0`) и формирует
  `PartyCommandCode.RecruitTroop` через `FillForRecruitTroop`
  (`0x0600569A`), количество: 1, либо весь доступный запас при
  `IsEntireStackModifierActive` / `recruitAll`, либо до 5 при
  «пятистеровом» модификаторе.
- `PartyScreenLogic.AddCommand` (`0x06002DE0`) → `ProcessCommand`
  (`0x06002DDF`) → `RecruitPrisoner` (`0x06002DE8`): валидация,
  списание доступности из `RightRecruitableData`, `-conformity * num`
  из XP плена, перенос `PrisonRoster → MemberRoster`, запись
  `RecruitedPrisonersHistory`.
- **Деньги здесь не тратятся**: наём плённика бесплатен, платится
  конформность (XP плена). Живые деньги окна не задействованы.

### 2.2. Экран найма добровольцев (RecruitmentVM) — основной путь

Открывается из игрового меню поселения (`MenuContext.OpenRecruitVolunteers`,
`CampaignSystem`, `0x06003692`). Это **отдельный экран**, не окно отряда.

- Предпросмотр: `RecruitmentVM.RefreshScreen` (`0x06001132`) создаёт
  `RecruitVolunteerTroopVM` для каждого добровольца нобилей; стоимость
  одной-unit считается **в конструкторе VM**:
  `PartyWageModel.GetTroopRecruitmentCost(character, MainHero, false)`
  (`0x060011A1`). Сумма корзинного списка — `RefreshPartyProperties`
  (`0x06001134`): `TotalCostText`, `IsDoneEnabled = cost ≤ Hero.Gold`,
  предупреждение о превышении лимита отряда.
- Добавление/удаление из корзины — только состояние VM
  (`OnRecruit` `0x06001133`, `OnRemoveFromCart` `0x0600113C`).
  Мир не изменяется до подтверждения.
- **Подтверждение**: `ExecuteDone` (`0x06001135`) → `OnDone`
  (`0x06001136`): проверка лимита отряда (при превышении — inquiry
  «Over Limit»), затем для каждой вещи корзины:
  `VolunteerTypes[index] = null`;
  `MainParty.MemberRoster.AddToCounts(character, 1, ...)`;
  `CampaignEventDispatcher.OnUnitRecruited(character, 1)`;
  и единственное списание `GiveGoldAction.ApplyBetweenCharacters(MainHero, null, sum, true)`.
- **Отмена**: `ExecuteForceQuit` (`0x06001137`) — при непустой корзине
  спрашивает подтверждение выхода и вызывает `ExecuteReset` + `ExecuteDone`;
  `ExecuteReset` (`0x06001138`) просто очищает корзину. Esc/закрытие
  без подтверждения — мир не тронут.
- «Recruit all» (`ExecuteRecruitAll` `0x06001139`) — лишь механическое
  добавление всех добровольцев в корзину; подтверждение то же.

Следствие: **регистрация после подтверждения** существует
естественно — `OnDone` изменяет реальный `MainParty.MemberRoster`
и единоразово списывает деньги. Точка регистрации в реестр мода —
обработчик `OnUnitRecruitedEvent` (см. п. 4).

### 2.3. Прочие способы добавить бойцов MainParty (вне экранов)

- `CampaignCheats.AddTroopsToParty` (`0x060003E6`, команда
  `campaign.add_troops`): `AddElementToMemberRoster` +
  обход лимита размера через статическое поле — **событий найма не
  генерирует**. Обход для отладки, не пользовательский путь.
- Найм ИИ-отрядов (`RecruitmentCampaignBehavior.ApplyInternal`
  `0x06004823` и др.) касается только не-MainParty отрядов.
- `AlleyCampaignBehavior` (подвальная бойня) — свой экран, в охвате не
  нужен.

## 3. Все пользовательские пути повышения

### 3.1. Окно отряда, кнопка «Upgrade» (основной путь)

- UI: `PartyTroopManagerPopUp.PartyUpgradeTroopVM` — список бойцов,
  `UpgradeTroopAtIndex` (`ViewModelCollection`, `0x06000566`):
  `PartyCharacterVM.Upgrades[i].ExecuteUpgrade()` при
  `IsAvailable && !IsInsufficient`.
- `UpgradeTargetVM.ExecuteUpgrade` (`0x060004C6`) → колбэк
  `PartyCharacterVM.Upgrade` (`0x060002B6`) →
  `PartyVM.ExecuteUpgrade` (`0x060003B1`):
  количество = 1, либо весь стек при `IsEntireStackModifierActive`,
  либо до 5 при пятистеровом; `FillForUpgradeTroop` (`0x06005699`);
  `PartyScreenLogic.AddCommand`.
- **Массового «Upgrade All» для MainParty нет**: найденная кнопка
  «Recruit all» относится к найму плёнников; `PartyUpgradeTroopVM`
  повышает по одному стеку/варианту за клик с удержанием модификаторов.
- Горячих клавиш/модификаторов, обходящих окно отряда, не найдено:
  все пути сходятся в `PartyScreenLogic.AddCommand → ProcessCommand`.

### 3.2. Исполнение команды повышения — staging-модель

`PartyScreenLogic.UpgradeTroop(PartyCommand)` (`0x06002DE7`):

1. `ValidateCommand` (`0x06002DE1`): элемент есть в **MemberRosters**
   (не prisoner!), количество достаточное, цель существует, хватает XP
   (`GetElementXp ≥ xpCost * count`), хватает денег
   (`heroGold + PartyGoldChangeAmount ≥ goldCost * count`), есть
   предмет требуемой категории, если задан.
2. Списывает XP из staging-ростера окна; уменьшает
   `CurrentData.PartyGoldChangeAmount` на `goldCost * count`;
   удаляет предмет категории из `RightOwnerParty.ItemRoster`
   (копия окна); переносит количество в `MemberRosters` с учётом
   раненых; пишет `UpgradedTroopsHistory` и `UsedUpgradeHorsesHistory`.

Ростеры окна — **копии** (`Initialize` → `BindRostersFrom`/
`CopyFromPartyAndRoster`: `PartyScreenData` копирует member/prisoner/
item rosters в свои дummies; `RightItemRoster` — новый `ItemRoster`,
но `RightRecruitableData` и ссылки на `RightParty` живые).
Значит до кнопки Done реальный `MainParty.MemberRoster` и деньги
героя не изменяются.

### 3.3. Commit и отмена окна

- Commit: `PartyScreenHelper.CloseScreen` →
  `ClosePartyPresentation` (`0x06000125`) →
  `PartyScreenLogic.DoneLogic(isForced)` (`0x06002DF8`):
  проверка денег, вызов `PartyPresentationDoneButtonDelegate`
  (в окне отряда — `DismissDoneHandler`, очищающий левый ростер),
  `GiveGoldAction.ApplyBetweenCharacters(null, MainHero,
  PartyGoldChangeAmount, false)` — **единственное списание денег**,
  `FireCampaignRelatedEvents` →
  `OnPlayerUpgradedTroops(from, to, count)` из истории, затем сброс
  всех изменений и `_initialData.CopyFromScreenData`.
- Отмена: `ClosePartyPresentation(fromCancel: true)` —
  `DoneLogic` не вызывается, `PartyScreenClosedEvent` получает
  `fromCancel=true`; изменения копий отбрасываются без событий.
- Событие повышения — `CampaignEvents.OnPlayerUpgradedTroopsEvent`
  (`MbEvent<CharacterObject, CharacterObject, int>`): срабатывает
  **один раз на пару (from, to) с суммарным числом** на всю операцию
  окна, в момент Done. Это точка регистрации после подтверждения
  для повышения.
- После Commit срабатывает также `DefaultSkillLevelingManager
  .OnUpgradeTroops` (лидерство-XP) — побочный эффект, не RelatedItem.

### 3.4. Иные пути повышения (не пользователя MainParty)

- `PartyUpgraderCampaignBehavior.UpgradeReadyTroops` (`0x06004691`):
  **только не-MainParty** отряды (`party != PartyBase.MainParty &&
  party.IsActive`), вызывается из `DailyTickParty` и `MapEventEnded`.
  Свой обходной механизм (roster money `PartyTradeGold`, шанс
  обновления, wage-лимит). В охвате мода не участвует, но подтверждает:
  у AI-повышения нет общего UI-пути — патчить нужно только окно
  отряда и, при необходимости, событие.
- `CampaignCheats`/арена/турниры — отладка и миссии, вне охвата.

## 4. Точки подтверждения для реестра мода

| Событие | Тип | Когда срабатывает | При отмене |
| --- | --- | --- | --- |
| `CampaignEvents.OnUnitRecruitedEvent(CharacterObject, int)` | `MbEvent` | `RecruitmentVM.OnDone` — после подтверждения экрана найма, по единице | нет |
| `CampaignEvents.OnPlayerUpgradedTroopsEvent(from, to, int)` | `MbEvent` | `DoneLogic` окна отряда — один раз на пару с суммарным числом | нет |
| `CampaignEvents.OnTroopRecruitedEvent(hero, settlement, source, troop, count)` | `MbEvent` | найм/волонтёры ИИ и добровольцы из карты; **не** срабатывает в `RecruitmentVM.OnDone` | нет |

Важное расхождение: `RecruitmentVM.OnDone` вызывает `OnUnitRecruited`,
а не `OnTroopRecruited` (последнее — путь ИИ/карты и плена через
`RecruitPrisonersAi`). Для регистрации **игроком нанятого** бойца
подходит `OnUnitRecruitedEvent`; для повышения — только
`OnPlayerUpgradedTroopsEvent` (в окне отряда), поскольку
`PartyUpgraderCampaignBehavior` MainParty пропускает.

Ограничение: оба события не несут количества «одной записи» и не
отличают, кто именно в PartyScreen работал; для реестра сличать
`MainParty.MemberRoster` до/после (или читать roster в момент
события) — решение за реализацией R6/R7.

## 5. Цена повышения: чтение и единственное списание

- Чтение: `CharacterObject.GetUpgradeGoldCost(PartyBase, int index)`
  (`0x06000B01`) → `PartyTroopUpgradeModel.GetGoldCostForUpgrade`
  → `DefaultPartyTroopUpgradeModel.GetGoldCostForUpgrade` (`0x06001A19`):
  `(cost(target) − cost(source)) / 2` (`/3` для наёмников/бандитов),
  затем перки (SoundReserves и др.), `RoundedResultNumber`.
  Для имперской ветки: `GetTroopRecruitmentCost`
  (`DefaultPartyWageModel`, `0x06001A23`) по level: recruit (level 6)
  → 20, infantryman (level 11) → 20 ⇒ разница 0, то есть **ванильная
  цена первого повышения recruit → infantryman равна 0** (без перков).
  Требование «денежная плата сохраняется» выполняется тривиально:
  платёж 0 допустим и единственное списание — всё тот же
  `PartyGoldChangeAmount` окна (0 в этом случае).
- Списывается один раз в `DoneLogic` через
  `GiveGoldAction.ApplyBetweenCharacters` (см. п. 3.3); до Done —
  только `CurrentData.PartyGoldChangeAmount`.
- Для собственной операции вне окна (предложение плана, раздел 3.2)
  цену можно читать тем же `GetUpgradeGoldCost` и списывать своим
  `GiveGoldAction`; модель стоимости при этом не дублируется.

## 6. Нулевой тир: не менять GetTier/Level

- `DefaultCharacterStatsModel.GetTier` (`0x06001779`):
  `min(max(ceil((Level − 5) / 5), 0), MaxCharacterTier)`; `imperial_recruit`
  (level 6) → тир 1, `imperial_infantryman` (level 11) → тир 2.
- `GetTier` глобален (используется в tooltip, ванильных проверках
  повышения, AI-повышении, добровольцах). Менять его или `Level`
  ради «нулевого тира» — затрагивает все эти места.
- Вывод (подтверждает works-план): «нулевой тир» — состояние мода
  («не экипирован»), игровые `Tier`/`Level` не изменяются.
  Требование «класс предмета ≥ тир цели» берётся из `UpgradeTargets`
  и тира **цели** (`imperial_infantryman`, тир 2) — см. R1.
- Проверено: `imperial_recruit` не является целью повышения ни одного
  войска (`spnpccharacters.xml`), то есть «нулевой тир» никогда не
  возникает как результат ванильного повышения.

## 7. Общие данные XML (контроль)

- `imperial_recruit`: level 6, `is_basic_troop="true"`,
  цели: `imperial_infantryman`, `imperial_archer`;
  без `upgrade_requires` (категория предмета не задана).
- `imperial_infantryman`: level 11, цель `imperial_trained_infantryman`,
  без `upgrade_requires`; четыре боевых варианта (R1).
- Следствие: ванильная проверка `UpgradeRequiresItemFromCategory`
  для первого повышения всегда проходит; требование комплекта мода —
  дополнительное правило, а не данные игры. Отказ ванильного окна для
  учтённых записей (план, раздел 3.2) не конфликтует с данными.

## 8. Итог R2

- Найм игрока подтверждается на отдельном экране добровольцев;
  регистрация возможна по `OnUnitRecruitedEvent` (после `OnDone`),
  отмена корзины мира не касается.
- Повышение игрока — только окно отряда (стaging-копии + история);
  commit по `OnPlayerUpgradedTroopsEvent`, отмена без событий;
  массового обхода (Upgrade All, хоткеи) нет — все пути сходятся
  в `AddCommand → ProcessCommand → UpgradeTroop`.
- Отказ до изменения roster/денег достигается тремя средствами:
  в окне — `ValidateCommand` + отмена окна; в собственном UI —
  проверка до commit; для учтённых записей — запрет ванильного
  обхода (план 3.2), опирающийся на единую точку `ProcessCommand`.
- Цена первого повышения читается `GetUpgradeGoldCost`; в base-данных
  равна 0; единственное списание — `GiveGoldAction` в `DoneLogic`.
- `GetTier`/`Level` не менять: нулевой тир — состояние мода.

Не подтверждено (остаток для игры): фактический порядок вызова
`OnUnitRecruitedEvent` относительно `GiveGoldAction` в `OnDone`
(статически: событие **до** списания денег в цикле корзины —
проверить в игре, критично ли это для реестра); поведение окна при
открытом PartyScreen с учтёнными записями; реальная цена с перками
в тестовой кампании.

## 9. Связанные рубежи

- R1 (варианты и классы): [equipment_variants_r1_1.5.7.md](equipment_variants_r1_1.5.7.md).
- R6 (сохранение и типы): регистрация реестра должна переживать
  save/load; сами события найма/повышения не сохраняются.
- R7 (минимальный UI): точка входа и отказ — разделы 3.2–3.3 плана.
