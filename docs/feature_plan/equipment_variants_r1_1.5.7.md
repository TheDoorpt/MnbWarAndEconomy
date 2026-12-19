# R1. Боевые варианты экипировки, слоты и классы в рантайме (Bannerlord 1.5.7)

Дата: 2026-12-19. Исследовательский рубеж R1 плана реализации
[first_economic_chain.md](first_economic_chain.md). Статус: **статический
анализ**; игра не запускалась, рантайм-выгрузка не выполнялась.

## 1. Источники

| Файл | SHA-256 |
| --- | --- |
| `bin/Win64_Shipping_Client/TaleWorlds.CampaignSystem.dll` | `D7E5C67A04EF83964C882FDA2A1F20F0E2AFAF2BFE31345ED31D1061C495D462` |
| `bin/Win64_Shipping_Client/TaleWorlds.Core.dll` | `CAE7BC303C46C3A9489C6C34F8DA2C05F72A430C81E218664E2C9771E7DB10EC` |
| `Modules/SandBoxCore/ModuleData/spnpccharacters.xml` (имперская пехота) | — |
| `Modules/SandBoxCore/ModuleData/items/weapons.xml`, `Modules/Native/ModuleData/crafting_pieces.xml` | — |

Токены ниже относятся к этим сборкам; декомпиляция через dnSpy MCP.

## 2. Откуда берутся боевые варианты в рантайме

- `BasicCharacterObject.get_AllEquipments()` (`Core`, `0x06000134`)
  возвращает `_equipmentRoster.AllEquipments` из загруженного
  `MBEquipmentRoster`; при пустом ростере — один `EmptyEquipment`.
  `MBEquipmentRoster.get_AllEquipments()` (`Core`, `0x06000905`)
  отдаёт список `_equipments` без копирования.
- `BasicCharacterObject.get_BattleEquipments()` (`Core`, `0x06000136`):
  `AllEquipments.Where(e => e.IsBattle)`.
  `CharacterObject.get_BattleEquipments()` (`CampaignSystem`, `0x06000AD2`)
  переопределяет это только для героев.
- Отсечение гражданского комплекта сделано **типом шаблона**:
  `Equipment.get_IsBattle()` (`Core`, `0x060002BF`) —
  `_equipmentType == EquipmentType.Battle`. В XML у `imperial_infantryman`
  боевые `EquipmentRoster` идут без `equipmentType` (Battle по умолчанию),
  а гражданский — `EquipmentSet id="empire_troop_civilian_template_t1"
  equipmentType="Civilian"`. Значит фильтр `BattleEquipments` исключает
  гражданский набор без отдельной проверки ID.
- Один вариант = один объект `Equipment` со слотами `EquipmentElement`
  (12 ячеек, `EquipmentElement` хранит `Item` + `ItemModifier`).
- Проверка «слот занят» — `EquipmentElement.IsEmpty`
  (`Item == null`); `Equipment.IsEmpty()` (`Core`, `0x060002CF`) проверяет
  все слоты.

**Следствие для `EquipmentVariantReader`:** список вариантов
`imperial_infantryman` — это `troop.BattleEquipments`; сигнатура варианта
для диагностики — индекс в этом списке плюс набор непустых слотов
(`EquipmentIndex → Item.StringId`). Отдельная таблица из XML не нужна.
Runtime-выгрузка подтвердит порядок и фактический класс; ожидаются ровно
3 боевых варианта (см. п. 5).

## 3. Слоты и виды предметов

`EquipmentIndex` (`Core`, enum `0x0200005A`):

| Слот | Значение | Примечание |
| --- | --- | --- |
| Weapon0..Weapon3 | 0..3 | `Item0..Item3` в XML |
| ExtraWeaponSlot | 4 | предметы с `DropOnWeaponChange/DropOnAnyAction` |
| Head / Body / Leg / Gloves / Cape | 5..9 | броня и плащ |
| Horse / HorseHarness | 10 / 11 | конница |

`Equipment.IsItemFitsToSlot(slot, item)` (`Core`, `0x060002E6`) — единственный
проверенный предикат «вид ↔ слот» по `item.ItemType`:

- `HeadArmor → Head`, `BodyArmor → Body`, `LegArmor → Leg`,
  `HandArmor → Gloves`, `Cape → Cape`;
- оружие/щит/метательное → любой оружейный слот 0..3,
  **но щит и оружие не различаются на уровне слота** — только классом
  оружия или `ItemType`;
- `Horse/Animal → HorseHarness`; `Banner`, `Book` — отдельные случаи.

Вывод: требование «меч, а не булава/топор» и «щит, а не оружие»
в рантайме строится **не по слоту**, а по:

- `item.ItemType` (`OneHandedWeapon`, `Shield`, …);
- `item.PrimaryWeapon.WeaponClass` (`WeaponComponentData.get_WeaponClass`,
  `Core`, `0x060004A6`): для меча — `OneHandedSword`, для щитов —
  `SmallShield`/`LargeShield` (`WeaponClass`, `0x020000E0`).
  У `ItemObject.PrimaryWeapon` (`Core`, `0x060003DF`) нет `WeaponComponent`
  → `null`, нужна явная проверка.
- Многорежимное оружие: `PrimaryWeapon` описывает только основной режим;
  для предиката «боец сможет использовать» его **недостаточно** как
  единственного доказательства (подтверждение R1: у `ItemObject` есть
  только `PrimaryWeapon` и `RelevantSkill` через него; отдельного
  «все режимы»-API у `ItemObject` не найдено — см. п. 6).

## 4. Класс предмета и стоимость

- `ItemObject.get_Tier()` (`Core`, `0x060003DC`):
  `clamp(round(Tierf), 0, 6) - 1`, enum `Tier1..Tier6`. Без
  `ItemComponent` возвращает `Tier1`.
- `ItemObject.get_Tierf()` (`Core`, `0x060003DA`):
  `TierfOverride` либо `ItemValueModel.CalculateTier(item)`.
- `DefaultItemValueModel.CalculateTier` (`Core`, `0x060006BD`):
  по компоненту предмета (armor/banner/weapon/horse/saddle), иначе `0`.
  Значит класс **вычисляется из крафтовых частей** и для любого
  загруженного предмета доступен в рантайме; у оружия смешивает
  крафтовую и боевую составляющие (см. исследование тиров).
- Базовая стоимость для подбора — `ItemObject.Value`
  (`Core`, `0x060003B4`, backing field, не зависит от модификатора).
- Проверка «боец сможет использовать» — `CharacterHelper.CanUseItem`
  (`CampaignSystem`, `0x060000C0`): `RelevantSkill`/`Difficulty`
  (у `imperial_infantryman` OneHanded=40, класс 2 — проходит),
  флаги пола, езда. Это **игровой** предикат пригодности вещи для бойца;
  он не заменяет проверку вида/класса мода.

## 5. Фактические варианты `imperial_infantryman` (XML-контроль)

Три боевых `EquipmentRoster` и один гражданский `EquipmentSet`:

| Слот | Вариант 1 | Вариант 2 | Вариант 3 |
| --- | --- | --- | --- |
| Item0 (Weapon0) | `empire_sword_1_t2` | `empire_sword_1_t2` | `empire_sword_1_t2` |
| Item1 (Weapon1) | `battered_kite_shield` | `battered_kite_shield` | `old_kite_shield` |
| Head | `arming_coif` | `arming_coif` | `imperial_mail_coif` |
| Body | `empire_warrior_padded_armor_a` | `empire_warrior_padded_armor_a` | `empire_warrior_padded_armor_b` |
| Leg | `empire_horseman_boots` | `empire_horseman_boots` | `empire_horseman_boots` |
| Gloves | `buttoned_leather_bracers` | — | `buttoned_leather_bracers` |
| Cape | — | `scarf` | — |

Каждый вариант — шесть непустых слотов; вариантов 1 и 3 требуют перчатки,
вариант 2 — плащ. Оружие всех вариантов — `empire_sword_1_t2`
(`crafting_template="OneHandedSword"`, части `empire_blade_4` и др.;
класс 2 по данным тиров). Это **XML-контроль**, не runtime-выгрузка:
итоговый класс каждого предмета и порядок вариантов должны быть
подтверждены `EquipmentVariantReader` в игре.

Проверено: у `CharacterObject` есть и `GetEquipmentByType`
(`CampaignSystem`, `0x06000B10`, возвращает первый боевой/гражданский
набор) — он не подходит для списка **всех** вариантов; использовать
`BattleEquipments`.

## 6. Тестовый меч `simple_sabre_sword_t2`

- `crafting_template="OneHandedSword"`, части `khuzait_*`
  (`khuzait_blade_6` tier 2 и др.) → 2 класс, `OneHandedSword`,
  подходит под порог 2 и слот Weapon0.
- Совместимость с целью — через `CharacterHelper.CanUseItem`:
  OneHanded у `imperial_infantryman` = 40 ≥ difficulty; ограничение пола
  у imperial_recruit/infantryman мужское — для мечей без `NotUsableByFemale`
  не блокирует (проверить на конкретном наборе кандидатов).

## 7. Блокировки инвентаря (гранулярность)

- Ключ блокировки — `Item.StringId + ItemModifier.StringId`
  (пустая строка, если модификатора нет):
  `PartyScreenLogic.GetItemLockStringID` (`CampaignSystem`, `0x06002E09`)
  и `SPInventoryVM.IsItemLocked` (`0x06000D59`) — одинаковый формат;
  источник — `SPInventoryVM.ProcessLockItem`/`SaveItemLockStates` →
  `ViewDataTrackerCampaignBehavior.SetInventoryLocks`
  (`0x0600499C`) → `GetInventoryLocks` (`0x0600499D`).
- Это **точная пара предмет/модификатор**, а не базовый ID.
  Следствие для мода: блокировка одного экземпляра не запрещает
  выдачу другой модификации того же предмета; и наоборот — при
  блокировке базового «незапечатанного» предмета без модификатора
  её ключ не совпадает с ключом модифицированного экземпляра.
  Раннее предположение «если блокировка задана на базовый предмет,
  нельзя обойти другой модификацией» **не подтверждается данными** —
  требуется отдельное решение (или согласование с пользователем).

## 8. Итог R1

- Источник вариантов: `CharacterObject.BattleEquipments`
  (боевой тип задаётся шаблоном, гражданский отсечён).
- Требование слота = (`ItemType`/`WeaponClass` вида) + (`EquipmentIndex`
  совместимости) + (`ItemObject.Tier ≥ min(тир цели, 6)`).
- Для меча нужен `WeaponClass.OneHandedSword`; `PrimaryWeapon` может
  быть `null` — явная проверка.
- Стоимость подбора — `ItemObject.Value`, сравнение ID — ordinal.
- Блокировки — точные пары item+modifier.

Не подтверждено (остаток для игры/реализации): фактический порядок и
классы runtime-выгрузки трёх вариантов; предикат многорежимного оружия;
политика «блокировка базового предмета vs модификации»; реальная
`CanUseItem` для всего набора кандидатов.