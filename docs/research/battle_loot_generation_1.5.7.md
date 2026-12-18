# Генерация боевых трофеев в Bannerlord 1.5.7

Дата: 2026-12-18. Статический анализ сборок целевой версии через dnSpy.Console.
Игра не запускалась; наблюдения не подтверждают работу патчей в сцене.

## Источники

Каталог: `D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord\bin\Win64_Shipping_Client`.
SHA-256 `TaleWorlds.CampaignSystem.dll` (`D7E5C67A...C495D462`) совпадает с
[проверкой версии](individual_equipment_version_gate.md). Декомпиляция выполнялась
`dnSpy.Console.exe` из `D:\inet_files\dnSpy-MCP-win-x64`. Оригинальные файлы не
изменялись.

## Цепочка применения результатов боя

| Сборка | Член | Токен | Наблюдение |
| --- | --- | --- | --- |
| `CampaignSystem` | `MapEvent.OnBattleWon` | `0x06002F6A` | Только для неигрового события сразу вызывает `CalculateAndCommitMapEventResults`; для боя игрока нет |
| `CampaignSystem` | `PlayerEncounter.DoApplyMapEventResults` | `0x06002AB7` | Вызывает `OnPlayerBattleEnd`, затем `_mapEvent.CalculateAndCommitMapEventResults()` |
| `CampaignSystem` | `MapEvent.CalculateAndCommitMapEventResults` | `0x06002F85` | При победителе: трофеи тел → предметы отряда → пленные → корабли → захват участников |
| `CampaignSystem` | `FieldBattleEventComponent.CanLootDefeatedPartyCasualties/Items` | `0x060030DC-0E` | Для полевого боя возвращает `CanLootAll()`: истина, кромеигрового примирённого отступления игрока |

Следствие: префикс над `CalculateAndCommitMapEventResults` выполняется один раз
для боя игрока (`PlayerEncounter`) и один раз для ИИ-боя, до того как ваниль
раздаёт трофеи и до захвата участников.

## Ванильная генерация трофеев с тел (`LootDefeatedPartyCasualties`)

Токен `0x06002F8E`, приватный метод `MapEvent`:

- Перебирает все отряды побеждённой стороны (обе стороны — только побеждённых
  нет: iterating `defeatedParties`); при наличии погибших/раненых запрашивает
  `BattleRewardModel.GetLootCasualtyChances(winnerParties, party)` —
  шансы победителей пропорциональны `ContributionToBattle` (`DefaultBattleRewardModel`,
  `0x06001706`); для поселения-города список пуст.
- Для каждого тела погибшего и каждого раненого случайным выбором по шансам
  назначает партию-победитель и вызывает `LootCasualtyCharacter` для **каждого**
  экземпляра; раненые тела лоотятся наравне с погибшими.
- `flag = IsPlayerMapEvent && PlayerSide == WinningSide`: только когда игрок
  победил, ведётся накопительный `ItemRoster itemRoster`, и в `LootCasualtyCharacter`
  передаётся `maxLootedItemsPerBodyForMainParty = MBRandom.RoundRandomized(num)`,
  где `num` — шанс главной партии; иначе `int.MinValue`.
- Итог: `OnLootDistributedToParty(MainParty, party, roster)` и
  `playerBattleParty.RosterToReceiveLootItems.Add(roster)` — трофеи игрового
  боя игрока попадают в `PlayerEncounter.RosterToReceiveLootItems`
  (`0x06002ABE`, экран `InventoryScreenHelper.OpenScreenAsLoot`).
- Для победившего ИИ (`IsNpcParty`) `RosterToReceiveLootItems` — это
  `party.ItemRoster` (`MapEventParty`, `0x06002FD1`).

## `LootCasualtyCharacter` (`0x06002F92`)

- Берёт `winnerParty.Party.LeaderHero`; если его нет — тело не даёт ничего.
- `expectedValue = GetExpectedLootedItemValueFromCasualty(leaderHero, casualty)`
  (`DefaultBattleRewardModel`, `0x060016FD`): `7.25 × level²`, для MainHero
  умножается на случайный `0.85..1.15`; `0` при `ForceHideoutSendTroops`.
- Победитель не `Hero.MainHero`: `gold = round(expected) × 0.018181818`
  (`GetAITradePenalty`) → `PartyTradeGold` + скилл; **предметов нет**.
- Победитель `Hero.MainHero` при `maxLootedItemsPerBodyForMainParty > 0`:
  до `max` итераций `GetLootedItemFromTroop(casualty, expected)`, каждый
  уникальный `Item.Type` добавляется в `mainPartyLootFromCasualties` один раз.

## `GetLootedItemFromTroop` / `GetRandomItem` (`DefaultBattleRewardModel`)

- `GetLootedItemFromTroop` (`0x060016FC`): случайный комплект из
  `casualtyCharacter.BattleEquipments` → `GetRandomItem(equipment, targetValue)`;
  перк `Metallurgy` может снять негативный модификатор ценового множителя.
- `GetRandomItem` (приватный, статический, `0x060016FD` ниже по токену `0x06001700`
  в той же декомпиляции): собирает до 12 слотов без `NotMerchandise`,
  сортирует по возрастанию `Item.Value`, затем от самого дешёвого к дорогому
  с вероятностью `0.325 × target / (max(target, value+0.1) × remaining)`
  выбирает предмет и назначает ему **новый случайный** модификатор из группы
  `ItemComponent.ItemModifierGroup.GetRandomItemModifierLootScoreBased()`.
  Иначе — `default(EquipmentElement)` (пусто).

Вывод: ванильный «лут с трупов» — это **новая случайная экипировка шаблона
бойца с новым случайным модификатором**, а не вещи, на которых телo было одето.
Индивидуальные предметы бойцов мода игра сама по себе не извлекает: патч
`SuppressTemplateLoot` исключает их из этой генерации на границе метода.

## Данные для механики доли

- Число бойцов стороны: `MapEventSide.RecalculateMemberCountOfSide()` — сумма
  `Party.NumberOfHealthyMembers` = `MemberRoster.TotalManCount - TotalWounded`
  (`MapEventSide`, `0x0600301D`). Вызывается в конце боя: погибшие уже удалены
  из `MemberRoster`, знаменатель «до сражения» этим значением не получить.
- Число бойцов **до сражения**: `MapEventParty.HealthyManCountAtStart`
  (`0x06002F..`, `[SaveableProperty]`, заполняется при вступлении в бой
  `= party.NumberOfHealthyMembers`) — единственный сохранённый снимок
  до сражения; для группы отрядов — сумма по `side.Parties`.
- `DiedInBattle`/`WoundedInBattle` (`MapEventParty`, `0x06002FDC/2FDD`):
  погибшие добавляются в `DiedInBattle`, раненые — в `WoundedInBattle`;
  `OnTroopKilled` сначала удаляет войскового из `Party.MemberRoster`.
- `BattleWreckage` (`0x06004B97`) копирует `DiedInBattle`/`WoundedInBattle`
  всех отрядов обеих сторон; штатно создаётся только для неигрового боя
  (`BattleWreckageCampaignBehavior.CanMapEventCreateWreckage`), для
  `IsPlayerMapEvent` — нет.

## Следствия для новой механики добычи

- Переработка ванильного лута: префикс над `LootDefeatedPartyCasualties`
  (приватный) может собрать всё снаряжение погибших обеих сторон в пул и
  остановить ванильную генерацию; для ИИ-победителя ваниль даёт золото,
  а не предметы, поэтому «весь дроп» ИИ-победителю требует отдельного
  решения (сейчас согласовано ванильное правило).
- Тела раненых в ванили лоотятся наравне с погибшими; принятое правило
  мода запрещает трофеи раненого — исключение должно проверять конкретного
  бойца, а не весь тип войска (существующий `SuppressTemplateLoot`).
- Сохранённый снимок «до сражения» — `HealthyManCountAtStart`.
  Он не нужен для уточнённого пользователем правила `1 / N`:
  N берётся из живых бойцов победителей, включая раненых, на момент
  применения результатов.
- Индивидуальные мечи и переработанный ванильный лут должны разделять
  учёт «передано/выбыло/остаток» один раз и без повторной выдачи после
  загрузки: фиксировать выбор в сохранении до экрана трофеев.

## Автономные проверки и границы доказательства

Токены и наблюдения получены из管理的 декомпиляции одной конкретной
установки; при замене сборок исследование нужно повторить. Числовые тесты
чистого расчёта не проверяют нативную сцену, экраны трофеев и Harmony.

## Допроверка фактической экипировки при исправлении ревью

Проверены через тот же dnSpy.Console, без запуска игры:

- `Mission.SpawnAgent` (`MountAndBlade`, `0x06001AEE`): выбирает комплект
  через `DecideAgentSpawnEquipment`, если он не передан явно, и вызывает
  `agent.InitializeSpawnEquipment(agentSpawnEquipment)` до возврата агента.
  В этот момент доступны переданный `AgentOrigin` и фактический
  `Agent.SpawnEquipment`. Лошадь создаётся отдельным внутренним вызовом;
  её слоты уже входят в комплект всадника.
- `MapEventParty.Troops` (`CampaignSystem`, `0x06002FD2`) возвращает
  индивидуальный flattened roster.
- `MapEventParty.OnTroopKilled` (`0x06002FDD`) сохраняет состояние погибшего
  по дескриптору в flattened roster и отдельно увеличивает `DiedInBattle`.
  Это позволяет сопоставить каждого погибшего со снимком его появления,
  а не перебирать все альтернативные шаблоны войск.
- `MapEventParty.Update` (`0x06002FDB`) очищает и перестраивает flattened
  roster; прежние дескрипторы после такой перестройки нельзя считать
  надёжными. При несовпадении числа/типов погибших или отсутствии снимка
  исправленный прототип отказывает до выдачи, не генерирует замену.
- Повторно проверен `CalculateAndCommitMapEventResults` (`0x06002F85`):
  штатная генерация трофеев тел вызывается внутри оригинала, после
  префикса мода. Поэтому запрет генерации должен опираться на успешную
  замену, а не на незавершённость личного журнала.

Реализация сохраняет снимок комплекта при появлении; изменения вещей
внутри сцены после появления (подбор/смена оружия) этим исследованием
не подтверждены и индивидуально не отслеживаются. При победе ИИ
сохранены ванильные награды прочих потерь и отдельная выдача учтённых
мечей, без применения доли игрока. Игровая интеграция требует новой приёмки.
