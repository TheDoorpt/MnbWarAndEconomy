# Первая цепочка: сверка R1–R6 и границы R7 (Bannerlord 1.5.7)

2026-12-19. Статическая перепроверка спорных мест перед обновлением
[плана этапа 2](../feature_plan/first_economic_chain.md). Источники:
локальные сборки, прочитанные через dnSpy, и
`Modules/SandBoxCore/ModuleData/spnpccharacters.xml`. Игрового прогона не было.
Далее токены без префикса относятся к `TaleWorlds.CampaignSystem.dll`.

| DLL (`TaleWorlds.*`) | SHA-256 |
| --- | --- |
| CampaignSystem | `D7E5C67A04EF83964C882FDA2A1F20F0E2AFAF2BFE31345ED31D1061C495D462` |
| CampaignSystem.ViewModelCollection | `4CBE024692CA9A3619A3B3C90CA6FA5772376B066A82327ABF5226B72F05268D` |
| Core | `CAE7BC303C46C3A9489C6C34F8DA2C05F72A430C81E218664E2C9771E7DB10EC` |
| ObjectSystem | `17348CC69E920683408886EFE14134D711EC9A203F3BFB74996F5601FDF27770` |

## 1. Виды, блокировки и режимы (R1)

- `PartyScreenLogic.GetItemLockStringID(EquipmentElement)` (`0x06002E09`):
  конкатенация `Item.StringId` и ID модификатора, при его отсутствии — пустая
  строка. Разделителя нет. Такую строку надо сравнивать с игровыми блокировками;
  для учёта вещей нужна именно пара, иначе разные пары могут дать одну строку.
- `Core: Equipment.IsItemFitsToSlot` (`0x060002E6`) допускает `null` для очистки
  слота. Это не проверка наличия предмета. У оружия с флагами сброса возможен
  только дополнительный слот. `Helpers.CharacterHelper.CanUseItem`
  (`0x060000C0`) принимает цель, `EquipmentElement` и `out TextObject reason`.
- Уточнение к [R1 §3](../feature_plan/equipment_variants_r1_1.5.7.md):
  `Core: ItemObject.Weapons` (`0x060003F7`) **есть**. Возвращает список
  `WeaponComponentData` либо `null`, как и `PrimaryWeapon` (`0x060003DF`)
  при отсутствии компонента. Флаг `NotUsableWithOneHand` используется
  в диагностике `MakeSureProperFlagsSetForOneAndTwoHandedWeapons`
  (`0x06000403`). Сам факт наличия вторичного режима не доказывает, что
  агент возьмёт меч именно так и сможет пользоваться щитом.

## 2. Найм, стоимость и состав (R2)

- `ViewModelCollection: RecruitmentVM.OnDone()` (`0x06001136`) считает сумму
  `TroopsInCart` и может выйти без покупки. Затем для каждой позиции очищает
  слот добровольца, добавляет одного бойца и рассылает `OnUnitRecruited`;
  **после цикла** снимает общую сумму и деактивирует экран.
  `CampaignEvents.OnUnitRecruitedEvent` (`0x0600075E`) содержит только тип и
  число. Вызов обработчика не доказывает завершение оплаты всей корзины.
- Исправление к [R2 §5](../feature_plan/first_economic_chain_r2_1.5.7.md):
  оба бойца в XML имеют `occupation="Soldier"`, уровни 6 и 11.
  `DefaultPartyWageModel.GetTroopRecruitmentCost` (`0x06001A23`) даёт
  **20** при уровне 6 и **50** при уровне 11 для этой пары без покупателя
  и с `withoutItemCost=true`. Именно так запрашивает цены
  `DefaultPartyTroopUpgradeModel.GetGoldCostForUpgrade` (`0x06001A19`).
  Итог до бонусов — **(50 − 20) / 2 = 15**, а не 0. Применяется в том числе
  `SoundReserves`. `CharacterObject.GetUpgradeGoldCost(PartyBase, int)`
  (`0x06000B01`) берёт цель из `UpgradeTargets[index]` и округлённый результат
  активной модели. Это не сумма корзины найма.
- `GiveGoldAction.ApplyBetweenCharacters` → `ApplyInternal`
  (`0x06004DBA` → `0x06004DB9`) ограничивает положительную сумму наличием
  золота у плательщика и рассылает `OnHeroOrPartyTradedGold`. Отключение
  уведомления не отменяет событие. Обратная проводка не откатывает слушателей.
- `PartyScreenLogic.AddCommand` → `ProcessCommand` (`0x06002DE0` →
  `0x06002DDF`) маршрутизирует `UpgradeTroop`, `RecruitTroop`, `TransferTroop`
  и `TransferAllTroops`. Последняя (`0x06002DEA`) перебирает исходный список
  и вызывает `TransferTroop` напрямую. Фильтр только на `command.Character`
  одиночного переноса не закрывает массовую команду.
- `UpgradeTroop` (`0x06002DE7`) списывает XP в копии ростера и меняет
  отложенный баланс, `DoneLogic` (`0x06002DF8`) завершает окно.
  Различать `CampaignEventDispatcher.OnPlayerUpgradedTroops` (`0x060004A8`)
  и подписку **`CampaignEvents.PlayerUpgradedTroopsEvent`** (`0x06000778`).
- `Roster.TroopRoster.AddToCounts` → `AddToCountsAtIndex`
  (`0x060029B4` → `0x060029B0`): при `xpChange=0` явного `SetElementXp`
  нет, но `removeDepleted=true` удаляет нулевую строку вместе с остатком XP.
  Меняются счётчики, вызывается `OwnerParty.OnRosterSizeChanged`. Автоматического
  переноса остатка в целевой стек в этих методах нет. Способ распорядиться
  положительным остатком последнего стека — решение механики, не вывод из API.

## 3. Тип кузни, сохранение и время (R3, R6)

`Settlements.Buildings.BuildingType` (`0x020003E4`) — **sealed**.
Поэтому применять [R3 §§3–4](../feature_plan/first_economic_chain_r3_1.5.7.md),
а не предложение о наследнике и `90U` из [R6 §6](../feature_plan/first_economic_chain_r6_1.5.7.md).
Штатная запись типа `23U` уже существует. `wae_town_smithy` — строковый ID
экземпляра. `ObjectSystem: MBObjectBase.IsInitialized` (`0x0600001B`) доступен
для чтения. `BuildingType.Initialize` (`0x06003C16`) перечисляет эффекты;
нужен пустой массив, не `null`. `GetProductionCost` (`0x06003C19`) обращается
по индексу уровня до 2 включительно. `Building` (`0x06003C00`) принимает
тип, город, прогресс и текущий уровень.

При загрузке регистрация игровых типов и восстановление графа предшествуют
`Campaign.OnInitialize` (последовательность R6 §4). `OnGameStart` годится
для инициализации объекта в текущем менеджере до чтения XML поселений;
это **не** точка до чтения всего сейва. Отдельный диапазон SaveSystem для
собственных данных мода не имеет отношения к `23U`.

`CampaignEvents.HourlyTickEvent` (`0x06000734`) — событие без аргументов;
`CampaignTime.Days(float)` (`0x0600109A`) переводит игровые дни в тики.
Время доставки и срок завершения можно сравнивать в одной шкале. Порядок
двух обработчиков в одном игровом часу этим не установлен.

## 4. Источник, доставка и потеря (R4)

| Точка | Что подтверждает |
| --- | --- |
| `VillageGoodProductionCampaignBehavior.TickGoodProduction(Village, bool initialProductionForTowns)` `0x060049D3` | Обычная положительная добыча добавляется деревне, затем `OnItemProduced`. При начальном заполнении товар может попасть прямо в `TradeBound` без такого события. |
| `CampaignEvents.OnItemProducedEvent` `0x060007C2` | Аргументы: предмет, поселение, количество. Необходимо отличать исходную деревню от мастерской города. |
| `VillagerCampaignBehavior.MoveItemsToVillagerParty(Village, MobileParty)` `0x06004A27` | Сначала плюс перевозчику, потом минус деревне. Четыре прохода с округлением; отката пары при исключении в теле нет. |
| `CampaignEvents.OnSettlementLeftEvent` `0x0600071E` | Отряд и покинутое поселение. |
| `VillagerCampaignBehavior.OnSettlementEntered` `0x06004A2E` → `SellGoodsForTradeAction.ApplyByVillagerTrade(Settlement, MobileParty)` `0x06004DF6` | Отдельный вызов продажи. Внешний обработчик также занимается налогами; пропускать его целиком нельзя. |
| `VillagerCampaignBehavior` `0x06004A41`, `0x06004A4A`, `0x06004A4E` | Покупка, исполнение грабежа и **расчёт** выкупа соответственно. Сам расчёт не свидетельствует о потере груза. |
| `CampaignEvents.OnLootDistributedToPartyEvent` `0x06000804`, `OnLootDistributedToParty` `0x06000805` | Порядок: победитель, проигравший, выданный `ItemRoster`. Проверять именно проигравшего и фактическую выдачу. |
| `CampaignEvents.MobilePartyDestroyed` `0x060006AE` | Подписка без префикса `On` и суффикса `Event`; аргументы `MobileParty`, `PartyBase`. Порядок очистки — [R4 §8](../feature_plan/first_economic_chain_r4_1.5.7.md). |

## 5. Выходы мастерских (R5)

`WorkshopsCampaignBehavior.GetItemsToProduce` (`0x06004AAA`) возвращает
список и `out int income`. Каждая сохранённая единица оценивается через
`workshop.Settlement.Town.GetItemPrice(element, null, true)`. Обе ветки
(`0x06004AA1`, `0x06004AA6`) проверяют доход до расхода. Критичное условие:
`CanPlayerWorkshopProduceThisCycle` и `CanNotableWorkshopProduceThisCycle`
(`0x06004AA4`, `0x06004AA7`) отсеивают нулевой доход при неотрицательном
пороге **в начатой кампании**. До `GameStarted` так полагаться на ноль нельзя.
Пустая исходная категория и пустой результат после фильтра — разные случаи:
в первом исходный метод уже может вызвать `FailedAssert`.

## 6. Проверенная часть R7

- `PlayerTownVisitCampaignBehavior.AddGameMenus` (`0x06004728`) создаёт
  меню `town` с `recruit_volunteers`, `trade`, `town_smithy` и др.
  `CampaignEvents.OnSessionLaunchedEvent` (`0x06000740`) передаёт
  `CampaignGameStarter`; его `AddGameMenuOption` (`0x060008F0`) принимает
  ID меню, уникальный ID пункта, текст, условие и действие.
- Для обычной встречи `EncounterGameMenuBehavior` (`0x0600418B`,
  `0x0600418C`, `0x06004189`) делегирует работу `Helpers.MenuHelper`.
  Приказ атаковать: `EncounterOrderAttackCondition` (`0x0600000E`),
  `EncounterOrderAttackConsequence` (`0x06000010`) → `EncounterOrderAttack`
  (`0x0600000F`) → изменение состояния встречи и `InitSimulation`.
  Личная атака: `EncounterAttackCondition` (`0x06000008`),
  `EncounterAttackConsequence` (`0x0600000A`); код может вызвать
  `BeHostileAction` ещё до выбора миссии. Проверка только при spawn запоздает.

Охват ограничен указанными вызовами. Для остальных меню, принудительных
сцен, отмены диалогов, обработки повторного нажатия и фактического порядка
игровых событий нужны отдельные проверки. Наличие метода не подтверждает
прохождение сценария, регистрацию патча или сохранение в игре.
