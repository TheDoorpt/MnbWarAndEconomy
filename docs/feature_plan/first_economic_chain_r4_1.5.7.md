# R4. Реальный груз жителей и защита резерва в Bannerlord 1.5.7

Рубеж R4 плана первой экономической цепочки. Документ относится к плану
[first_economic_chain.md](first_economic_chain.md) (общая цепочка
`docs/works/first_economic_chain.md`).

Дата: 2026-12-19. Исследовательский рубеж R4 плана реализации
[first_economic_chain.md](first_economic_chain.md). Статус: **статический
анализ**; игра не запускалась, кампания не симулировалась.

## 1. Источники

| Файл | SHA-256 |
| --- | --- |
| `bin/Win64_Shipping_Client/TaleWorlds.CampaignSystem.dll` | `D7E5C67A04EF83964C882FDA2A1F20F0E2AFAF2BFE31345ED31D1061C495D462` |

Токены ниже относятся к этой сборке; декомпиляция через dnSpy MCP.
Ранние основания — [предпроверка](../research/first_economic_chain_preflight_1.5.7.md) §4
и [исследование событий мира](../research/economy_world_events_research.md) §4.

Все методы — `TaleWorlds.CampaignSystem`, если не указано иное.

## 2. Нативная погрузка: `MoveItemsToVillagerParty`

`VillagerCampaignBehavior.MoveItemsToVillagerParty(Village, MobileParty)`,
`0x06004A27` — **статический**, без возвращаемого значения, единственный
вызывающий — `LoadAndSendVillagerParty` (`0x06004A26`):

```csharp
ItemRoster itemRoster = village.Settlement.ItemRoster;
float num = villagerParty.InventoryCapacity - villagerParty.TotalWeightCarried;
for (int i = 0; i < 4; i++)
  for (int j = 0; j < itemRoster.Count; j++)
    {
      int num2 = MBRandom.RoundRandomized(amount * 0.2f);
      // вес: если num2 * weight > num, num2 = Ceiling(num / weight),
      // при num2 <= 0 элемент пропускается (goto IL_00CC)
      villagerParty.Party.ItemRoster.AddToCounts(element, num2);
      itemRoster.AddToCounts(element, -num2);
    }
```

Свойства, важные для учёта рейса:

- Переносит **~20% каждого стека** с случайным округлением
  (`RoundRandomized`), до 4 проходов по инвентарю деревни. Для стека из 1
  предмета `0.2` обычно округляется в 0 — элемент не грузится; повторные
  отправки нужны, пока нужное количество не окажется у перевозчика.
  Тестовая квота 1 `iron` поэтому требует запаса в складе и ожидания
  штатных отправок (см. п. 14.3 плана).
- Уменьшение склада деревни и **+N** элементов инвентаря перевозчика — **одни и те же
  `AddToCounts`**: физическая пара «деревня −N / перевозчик +N» внутри одного
  метода. Копий и потерь у переноса нет.
- Ограничение — свободный вес (`InventoryCapacity − TotalWeightCarried`);
  при нехватке количество элемента урезается `Ceiling`, элемент может быть
  полностью пропущен. Отката нет: **частичная погрузка — нормальное и
  необратимое состояние** (ответ на «что при исключении после частичного
  переноса»: исключать надо **до** вызова, не после).
- Единственная точка входа в погрузку — `LoadAndSendVillagerParty`
  (`0x06004A26`): записывает `_villageLastVillagerSendTime[village] =
  CampaignTime.Now`, вызывает загрузку, затем `SendVillagerPartyToTradeBoundTown`.
  Единственный вызывающий — `ThinkAboutSendingItemToTown` (`0x06004A23`).

**Вывод для учёта:** подтверждённая погрузка вычисляется снимками точной
пары `iron` (EquipmentElement) у деревни и перевозчика **до/после**
`MoveItemsToVillagerParty` (или обёртки `LoadAndSendVillagerParty`);
увеличение у перевозчика = подтверждение. Это и есть техническое условие
«нельзя начинать учёт рейса по одной ссылке на отряд».

## 3. Деревня перевозчика

`VillagerPartyComponent.Village` (`get_Village`, `0x06002E85`) — поле,
заполняемое при создании; `OnInitialize` (`0x06002E8F`) связывает
`Village.VillagerPartyComponent = this`. `get_HomeSettlement`
(`0x06002E88`) возвращает `Village.Settlement`.

Отряд жителей создаётся **только** через
`VillagerCampaignBehavior.CreateVillagerParty` (`0x06004A25`) →
`VillagerPartyComponent.CreateVillagerParty` (`0x06002E89`) →
`MobileParty.CreateParty` (`0x06002C7A`, уникальный `StringId` через
`CampaignObjectManager.FindNextUniqueStringId`). `IsVillager` выставляется
`UpdatePartyComponentFlags` (`0x06002C88`) по типу компонента.

**Вывод:** конкретный перевозчик даёт **свою** деревню надёжно — через
компонент, не через имя или историю. Связь «рейс ↔ деревня» может
опираться на `villagerParty.VillagerPartyComponent.Village`.

## 4. Момент фактического выхода из деревни

`LoadAndSendVillagerParty` лишь ставит цель:
`SendVillagerPartyToTradeBoundTown` (`0x06004A2D`) →
`MoveVillagersToSettlementWithBestNavigationType` (`0x06004A32`) →
`SetPartyAiAction.GetActionForVisitingSettlement`. Отряд может **wait** в
деревне (цель поставлена, выхода ещё нет).

Фактический выход выполняется движком тиков:
`CampaignTickCacheDataStore.Tick` (`0x060010DD`) →
`CheckExitingSettlementParallel` (`0x06002C76`): если цель ≠ текущее
поселение и переход не начат — отряд попадает в список выходящих;
`Tick` вызывает `LeaveSettlementAction.ApplyForParty` (`0x06004DD7`):
`CurrentSettlement = null`, событие `OnSettlementLeft`.

**Вывод:** переход `Loaded → InTransit` подтверждается не вызовом загрузки,
а событием `OnSettlementLeft` от домашней деревни / `CurrentSettlement ==
null` при движении к цели. Пока жители ждут в деревне — кузня ничего не
получает (штатное поведение, п. 14.3 плана).

## 5. Вход в город и граница обычной продажи

`EnterSettlementAction.ApplyForParty` (`0x06004DA5`) →
`ApplyInternal` (`0x06004DA4`) → `OnBeforeSettlementEntered` →
**`OnSettlementEntered`** → `OnAfterSettlementEntered`.

`VillagerCampaignBehavior.OnSettlementEntered` (`0x06004A2E`): при
`settlement.IsTown` вызывает `SellGoodsForTradeAction.ApplyByVillagerTrade`
(`0x06004DF6`) — **единственный вызывающий** этой обёртки (проверено
`find_callers`). Входа в деревню касается отдельно: при
`settlement.IsVillage && PartyTradeGold != 0` — отряд сдаёт выручку в
`TradeTaxAccumulated` деревни.

`SellGoodsForTradeAction.ApplyInternal` (`0x06004DF5`, ветка
`VillagerTrade`):

- продаёт **до конца инвентаря** перевозчика, но количество ограничено
  деньгами города: `min(count, town.Gold / itemPrice)`;
- проданное идёт в `settlement.ItemRoster` города, выручка — в
  `PartyTradeGold` отряда;
- для `PackAnimal` сохраняется половина запаса (`0.5 * TotalManCount`) —
  на `iron` не влияет;
- повторного вызова продажи у этого же отряда в этом же входе нет.

**Вывод:** граница «доставка до обычной продажи» — `ApplyByVillagerTrade` /
`OnSettlementEntered` до нативной продажи. Узкая точка: единственный
вызывающий `ApplyByVillagerTrade` — `OnSettlementEntered`, значит
передачу резерва можно вставить **до** продажи этим вызовом (префикс на
`ApplyByVillagerTrade` или на `OnSettlementEntered` для этого отряда).
Если город — не назначенный получатель, продажа съест резерв незаметно
(нужен guard п. 14.5).

## 6. Все пути продажи/изъятия груза жителей

| Путь | Токен | Что делает с грузом |
| --- | --- | --- |
| Обычная продажа в городе | `0x06004DF5/0x06004DF6` | Часть груза → рынок города, выручка → отряду; остаток → перевозчику |
| Покупка игроком в диалоге | `0x06004A41` | Весь не-`PackAnimal` груз → MainParty за золото; резерв может быть выкуплен |
| Выкуп/грабёж в диалоге | `0x06004A4A`, `0x06004A4E` | Часть груза и золота → MainParty (враждебные жители) |
| Боевой трофей при разгроме | `MapEvent.LootDefeatedPartyItems` `0x06002F8D` | Груз проигравшего жителей → победителям (шансы по вкладу; перк `Roguery.KnowHow` усиливает трофей против каравана/жителей, `0x06001704`) |
| Уничтожение отряда | `MobileParty.RemoveParty` `0x06002C50` | `ItemRoster.Clear()` — остаток груза исчезает физически |
| Набег на деревню | `RaidEventComponent.Update` `0x060030C4` | Забирает из **склада деревни**, не из отряда жителей |

Прочие покупатели (`PartiesBuyFood`, `PartiesBuyHorse`, караваны,
лорд-отряды) с инвентарём жителей не торгуют — проверено `find_callers`
`SellItemsAction.Apply`.

**Вывод:** для резерва критичны три не-торговых пути: выкуп игроком,
диалоговая грабёж, разгром в бою. Их и должен отслеживать учёт рейса
(состояния `Released/Lost/Uncertain` п. 6.4 плана).

## 7. Возврат домой, осада, смена TradeBound, MapEvent

- **Возврат домой:** `ThinkAboutSendingInsideVillagersToTheirHomeVillage`
  (`0x06004A31`) — в городе с шансом 0.2 за такт отправляет жителей домой;
  в деревне с грузом > 1 не по месту — обратно в торговый город.
- **Осада:** `OnSiegeEventStarted` (`0x06004A1D`) ставит `SetMoveModeHold`
  осаждаемым жителям; `HourlyTickParty` (`0x06004A2B`) при цели-городе под
  осадой/войне разворачивает отряд: с грузом > 1 — в текущий торговый город,
  иначе — домой (`TrySendingVillagerPartyToVillage` `0x06004A2C`).
- **Смена `TradeBound`:** `VillageTradeBoundCampaignBehavior.UpdateTradeBounds`
  (`0x06004A5A`) вызывается при новой игре, загрузке, войне, мире, смене
  владельца, смене королевства, уничтожении клана. `set_TradeBound`
  (`0x06003AA7`) **не уведомляет отряды**: уже отправленный рейс держит
  старую цель до прибытия; перенаправление происходит только через
  `HourlyTickParty` при невалидной цели. Значит «прибытие не в тот город»
  возможно штатно — обоснование guard'а торговли (п. 14.5).
- **MapEvent:** `HourlyTickParty` сразу выходит при `MapEvent != null`;
  в бою груз защищает себя разгром (п. 6).
- **Уничтожение отряда:** уничтожение по невалидному компоненту
  (`HourlyTickParty`), по нулю живых (`DestroyVillagerPartyIfMemberCountIsZero`
  `0x06004A2A`), по итогу боя (см. п. 8).

## 8. Порядок: разгром → уничтожение → очистка инвентаря

Проверенная последовательность (кода, не наблюдение):

1. `MapEvent.set_BattleState` → `OnBattleWon` (`0x06002F6A`) →
   `CalculateAndCommitMapEventResults` (`0x06002F85`) →
   `LootDefeatedPartyItems` (`0x06002F8D`): груз **реально переносится**
   проигравшемуся в `RosterToReceiveLootItems` победителей
   (`MapEventParty.get_RosterToReceiveLootItems` `0x06002FD1`: для NPC —
   собственный инвентарь, для игрока — `PlayerEncounter`), затем событие
   `OnLootDistributedToParty`.
2. `FinishBattle` → `FinalizeEventAux` (`0x06002F98`) →
   `MapEventSide.HandleMapEventEnd` (`0x06003023`) →
   `HandleMapEventEndForPartyInternal` (`0x06003024`): при нуле живых —
   `DestroyPartyAction.Apply` (`0x06004D81`).
3. `DestroyPartyAction.ApplyInternal` (`0x06004D80`): сначала событие
   `OnMobilePartyDestroyed` (`CampaignEventDispatcher` `0x06000446`),
   потом `RemoveParty` (`0x06002C50`) с `ItemRoster.Clear()`.

**Вывод:** разграбленный груз **уже у победителей** к моменту очистки
инвентаря — нельзя «вернуть» или «удалить» его как дубликат. Слушатель
`OnLootDistributedToParty` видит новый груз уже в инвентаре победителя;
слушатель `OnMobilePartyDestroyed` видит ещё нетронутый инвентарь.
Для рейса: событие `OnLootDistributedToParty` с `defeatedParty.IsVillager` —
подтверждённая потеря резерва (`Lost`), а не догадка по количеству.

## 9. Сохранение и загрузка

- `VillagerCampaignBehavior.SyncData` (`0x06004A1F`) сериализует
  `_villageLastVillagerSendTime` (`Dictionary<Village, CampaignTime>`),
  `_lootedVillagers`, `_interactedVillagers`. Инвентари отрядов и деревни —
  обычные сохраняемые контейнеры.
- При загрузке `MobileParty.PreAfterLoad` (`0x06002BE1`) пересоздаёт флаги
  компонента и может уничтожить отряды по миграционным правилам
  (до v1.3.0 — отряды без фракции).
- `VillageTradeBoundCampaignBehavior.OnGameLoaded` (`0x06004A55`)
  пересчитывает все `TradeBound` **при каждой загрузке** — сохранённая
  привязка может измениться после загрузки; рейс должен сверять адрес
  заново (п. 14.5, «смена TradeBound»).

## 10. Итог R4

Проверено статически:

- [x] Погрузка — единственная точка `MoveItemsToVillagerParty`
      (`0x06004A27`); снимки до/после пары `iron` дают подтверждённый
      перенос; частичная погрузка нормальна и необратима; квота 1 требует
      ожидания штатных отправок.
- [x] Деревня перевозчика берётся из `VillagerPartyComponent.Village` —
      привязка при создании, не переиспользуется.
- [x] Выход из деревни подтверждается `LeaveSettlementAction` /
      `OnSettlementLeft`, не вызовом загрузки.
- [x] Граница доставки — `OnSettlementEntered` →
      `ApplyByVillagerTrade` (единственный вызывающий); продажа
      ограничена деньгами города, груз продаётся не полностью.
- [x] Все пути изъятия груза: продажа, выкуп игроком, диалоговая грабёж,
      боевой трофей, очистка при уничтожении; набег трогает только склад.
- [x] Порядок «трофей → уничтожение → очистка» подтверждён: разграбленный
      груз уже у победителя; `OnLootDistributedToParty` и
      `OnMobilePartyDestroyed` — две разные точки наблюдения.
- [x] Смена `TradeBound` не уведомляет отряды; пересчёт происходит при
      загрузке — рейс обязан сверять получателя после загрузки.
- [x] Исключение в нативной погрузке возможно только **до** вызова
      (нет отката, нет возвращаемого значения).

Остаток для игры (R6/приёмка): фактический ритм отправок и округления
`RoundRandomized` при квоте 1; поведение guard'а торговли при прибытии не в
тот город; round-trip рейса и снимков через сохранение; перехват груза
победителем в живом бою.