# ID фифов и владение деревнями в Bannerlord 1.5.7

Дата: 2026-12-22. Источник: игровая приёмка P10 мода (кампания
`startSession`, игра 1.5.7), декомпиляция `TaleWorlds.CampaignSystem`
через dnSpy MCP, данные `Sandbox/ModuleData/settlements.xml`.
Оригинальные файлы игры не изменялись.

## 1. `Town`/`Village` — компоненты поселяния, а не поселяния

Проверено по типам игры (dnSpy) и поведению в кампании:

- `Town`, `Village` наследуют `SettlementComponent`
  (`TaleWorlds.CampaignSystem.Settlements`), который наследуется от
  `MBObjectBase`; у компонента есть собственная ссылка `Settlement`.
- `StringId` компонента — это ID **компонента** из XML, а не поселяния:
  для деревни Beglomar компонент `village_comp_B1_3`
  (`<Village id="village_comp_B1_3" ...>` внутри
  `<Settlement id="village_B1_3">`), для города Marunath —
  `town_comp_B1` (`<Town id="town_comp_B1">` внутри
  `<Settlement id="town_B1">`).
- `Settlement.StringId` — именно тот ID, который используют команды,
  отчёты и сохранения мода (`town_B1`, `village_B1_3`).

Следствие для мода: любой поиск фифа по «строковому ID города/деревни»
обязан сравнивать через `fief.Settlement.StringId`; сравнение
`fief.StringId` с ID поселяния никогда не совпадает. Проявление:
`wae.setup_chain` отказывал «The town 'town_B1' is not loaded», а
`wae.chain_candidates` печатал IDs компонентов
(`village_comp_B1_3: bound=town_comp_B1`). Исправлено в коммите b1cfe73
(хелпер `SettlementAddress`, сопоставление через `Settlement`).

Практическое правило для новых патчей/команд: не выводить и не принимать
`StringId` компонента фифа; для отображения и аргументов команд брать
`Settlement.StringId`.

## 2. Владение деревни производно от привязанного города

Проверено в игре (2026-12-22):

- До передачи города и деревня, и город принадлежали Battania
  (`ownerClan=fen Gruffendoc`).
- `gm.settlement.set_owner_clan town_B1 player_faction` (GameMaster
  v1.4.5.1) передал город клану игрока. Деревня `village_B1_3` после
  этого сама показала `owner=test`, `ownerClan=chainFeature`,
  `faction=chainFeature` — без отдельной команды.
- Отдельная передача деревни невозможна ни ванильной командой, ни
  GameMaster: `campaign.give_settlement_to_player` отвечает
  «Settlement must be castle or town»; обе команды BLGM
  (`set_owner`, `set_owner_clan`) — «has no town likely because it is
  not a castle of city».

Следствие для приёмки: для пары «деревня → город» достаточно передать
клану игрока **город** — деревня-источник сменит владельца вместе с
TradeBound-владельцем. Требование мода «деревня принадлежит клану
игрока» (§4.2 `feature_test.md`) выполняется автоматически.

## 3. Загрузка сохранений через мост

Повторное подтверждение защиты `SaveLoadGuard` (см.
`mcp_save_reload_hang_1.5.7.md`): загрузка из главного меню при
отсутствии активной кампании прошла штатно дважды (ожидание карты
5.6–6.3 с); сохранение `core/save_game` + `core/wait_for_save` сработали
(сейв `WAE2_CONFIGURED`). Опасный сценарий — загрузка из активной
кампании — по-прежнему запрещён guard'ом.

## Ограничения

- Связь «владелец деревни = владелец привязанного города» проверена на
  одной паре при независимом клане игрока; общее правило для всех
  фракций/осад не исследовалось.
- Версия BLGM v1.4.5.1 собрана под более старую игру; её команды
  города/замка работают, деревни осознанно не поддерживает.