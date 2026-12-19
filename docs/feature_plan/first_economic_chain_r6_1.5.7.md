# R6. Сохранение и типы данных в Bannerlord 1.5.7

Рубеж R6 плана первой экономической цепочки. Документ относится к плану
[first_economic_chain.md](first_economic_chain.md) (общая цепочка
`docs/works/first_economic_chain.md`).

Дата: 2026-12-19. Исследовательский рубеж R6 плана реализации
[first_economic_chain.md](first_economic_chain.md). Статус: **статический
анализ**; игра не запускалась, round-trip сейва не выполнялся.

## 0. Что сделано в этом исследовании

Ход работы (только чтение, без изменения кода мода и файлов игры):

1. Прочитаны план `first_economic_chain.md` (разделы R6, §6, §8.4),
   `docs/development_rules.md`, предпроверка и исследования R3/R5,
   существующий код прототипа (`EquipmentPrototypeCampaignBehavior`,
   `EquipmentBattleCampaignBehavior`, тесты `*SaveTests`).
2. Декомпилированы и прослежены по вызовам ключевые точки
   (`CampaignBehaviorDataStore`, `CampaignBehaviorManager`,
   `SaveableTypeDefiner`, `DefinitionContext`, `SaveContext`,
   `LoadContext`, `MBObjectManager`, `MBObjectBase`, `Game`,
   `Campaign`, `SandBoxGameManager`, `SaveHandler`) — токены и
   последовательности в разделах 2–6.
3. Зафиксированы SHA-256 использованных сборок (раздел 1).
4. Сверено с публичной документацией
   `docs.bannerlordmodding.com/_csharp-api/savesystem/` (SyncData,
   SaveableTypeDefiner, JSON-альтернатива) — расхождений с кодом нет.
5. Результаты оформлены в этот документ; статически выполненные пункты
   R6 отмечены в плане `first_economic_chain.md` со ссылкой сюда.
6. Не выполнялось: запуск игры, round-trip сейва, изменение C#, сборка
   и тесты (код не менялся), коммиты (отдельное разрешение).

## 1. Источники

| Файл | SHA-256 |
| --- | --- |
| `bin/Win64_Shipping_Client/TaleWorlds.CampaignSystem.dll` | `D7E5C67A04EF83964C882FDA2A1F20F0E2AFAF2BFE31345ED31D1061C495D462` |
| `bin/Win64_Shipping_Client/TaleWorlds.Core.dll` | `CAE7BC303C46C3A9489C6C34F8DA2C05F72A430C81E218664E2C9771E7DB10EC` |
| `bin/Win64_Shipping_Client/TaleWorlds.SaveSystem.dll` | `7C5A1E199007B0125C5091B0E85B1035E7AEAFAAAA588E0200FB0D2777A9AE7A` |
| `bin/Win64_Shipping_Client/TaleWorlds.ObjectSystem.dll` | `17348CC69E920683408886EFE14134D711EC9A203F3BFB74996F5601FDF27770` |
| `bin/Win64_Shipping_Client/TaleWorlds.MountAndBlade.dll` | `EAEC5C773AC9E936670790B16333BC765F949629B6D10ECD5CF5EA2346BB2406` |
| `Modules/SandBox/bin/Win64_Shipping_Client/SandBox.dll` | `194B44E6B427BF49D50FA4235434A221C8D7D0581300CF82D3166C791F582B9C` |

Токены ниже относятся к этим сборкам; декомпиляция через dnSpy MCP.
Дополнительно использована публичная документация
`https://docs.bannerlordmodding.com/_csharp-api/savesystem/`
(SyncData, SaveableTypeDefiner, JSON-альтернатива) — она совпадает с
проверенным кодом и не является единственными основаниями.
Ранние основания — [предпроверка](../research/first_economic_chain_preflight_1.5.7.md)
и [R3](first_economic_chain_r3_1.5.7.md) (регистрация `wae_town_smithy`).

Если не указано иное, методы — `TaleWorlds.CampaignSystem` или
`TaleWorlds.SaveSystem` согласно заголовку раздела.

## 2. Два независимых механизма сохранения

В игре сосуществуют два механизма, их нельзя путать:

### 2.1. `CampaignBehaviorBase.SyncData(IDataStore)` — контракт поведения

- Единственная точка сохранения данных мода через кампанийное поведение.
  Вызывается движком для каждого зарегистрированного поведения.
- Сохраняет **граф Managed-объектов**: значения кладутся в
  `CampaignBehaviorDataStore.BehaviorSaveData._records`
  (`Dictionary<string, object>`), а сам data-store —
  `[SaveableField(1)]` поле `CampaignBehaviorManager`
  (`CampaignBehaviorDataStore` зарегистрирован как класс
  `SaveableCampaignTypeDefiner.DefineClassTypes` с local id 17 →
  TypeSaveId **330017**).
- Ключ `stringId` внутри behavior-хранилища уникален **в пределах одного
  поведения** (`CampaignBehaviorDataStore.SaveBehaviorData` кладёт по
  `campaignBehavior.StringId`; `StringId` по умолчанию — имя класса,
  `CampaignBehaviorBase..ctor` `0x0600037F`).
- Обнаружение коллизий behavior-ключей: `SaveBehaviorData`
  (`0x06000387`) при дубле `StringId` пишет
  `Debug.FailedAssert("trying to save multiple behaviors with the same
  stringid")` — два поведения одного типа с одинаковым `StringId`
  затрут друг друга. Новый behavior мода должен иметь **отличный тип и
  StringId** (или явно переданный `StringId` в конструктор).
- Загрузка: `CampaignBehaviorDataStore.LoadBehaviorData`
  (`0x06000389`) ищет точный `StringId`; при отсутствии — **fallback по
  `Contains(nameOfBehaviorType)`** и переиспользует чужую запись.
  Это источник тихой подмены данных при переименовании/двух похожих
  классах. Вывод для мода: не переименовывать классы поведения этапа 2
  без новой схемы и явного миграционного правила.
- Тестовый `MemoryDataStore` в
  `tests/WarAndEconomy.Tests/EquipmentPrototypeSaveTests.cs` повторяет
  контракт «есть ключ/нет ключа» (`SyncData<T>` возвращает `false` при
  отсутствии ключа) и **не проверяет** регистрацию типов и реальную
  сериализацию — это подтверждено и в плане (§6.6), и здесь.

### 2.2. `SaveableTypeDefiner` — регистрация собственных сериализуемых типов

- Для сохранения **своих** классов/структур/контейнеров нужен собственный
  наследник `TaleWorlds.SaveSystem.SaveableTypeDefiner`
  (`TaleWorlds.SaveSystem`, `0x02000015`).
- Регистрация не требуется: `DefinitionContext.CollectTypes`
  (`0x0600032B`) сканирует **все загруженные сборки, ссылающиеся на
  TaleWorlds.SaveSystem** (`GetSaveableAssemblies`, `0x0600032A`) и
  создаёт по одному экземпляру каждого **неабстрактного** подкласса
  `SaveableTypeDefiner` через `Activator.CreateInstance` — вложенные
  классы включительно (так устроены дефинеры внутри
  `ClanFleetManagementCampaignBehavior` и т.п. в NavalDLC/SandBox).
- Вызовы `Define*` идут в фиксированном порядке
  (`DefinitionContext.FillWithCurrentTypes`, `0x06000329`):
  Basic → Class → Struct → Interface → Enum → RootClass →
  GenericStruct → GenericClass → Container → ConflictResolvers, затем
  сбор полей/свойств и инициализация автогенерированных save-менеджеров.
- Методы регистрации абсолютный id получают как `saveBaseId + saveId`
  (`SaveableTypeDefiner.AddClassDefinition` `0x06000077` и аналоги):
  `new TypeDefinition(type, this._saveBaseId + saveId, resolver)`.
- Для контейнеров `ConstructContainerDefinition(type)` регистрирует
  `ContainerSaveId(ContainerType, elementSaveId, valueSaveId)`; для
  `List<T>` автоматически добавляются и `MBList<T>`
  (CustomList), и `MBReadOnlyList<T>` (CustomReadOnlyList)
  (`DefinitionContext.ConstructContainerDefinition`, `0x06000331`).
  Контейнер **без** регистрации даёт
  `Debug.FailedAssert("Cant find definition for ...")` при сохранении
  (`SaveContext.CollectContainerObjects`, `0x060001E0`).
- Свойства/поля класса сохраняются только с
  `[SaveableField(n)]` / `[SaveableProperty(n)]`
  (`TypeDefinition.CollectFields`/`CollectProperties`; дубликат
  MemberTypeId — ошибка в `TypeDefinition.Errors`), `n` — **локальный**
  id внутри типа; для наследников игровых типов нумерация продолжается
  после занятых базой (пример из доктестов: `InformationData` — с 6).
- `LoadInitializationCallback` / `LateLoadInitializationCallback`
  собираются автоматически (`TypeDefinition.CollectInitializationCallbacks`)
  и вызываются движком загрузки (`LoadCallbackInitializator`,
  `TaleWorlds.SaveSystem.Load`).

### 2.3. Что происходит при коллизии TypeSaveId

- `DefinitionContext.AddClassDefinition` (`0x0600031E`) кладёт
  определения в `Dictionary<SaveId, ...>` через `Add` — **дубликат
  TypeSaveId бросает `ArgumentException`** при построении контекста.
- Контекст строится: при загрузке — `SaveManager.Load` (`0x060000CA`)
  всегда заново (`new DefinitionContext(); FillWithCurrentTypes()`), при
  сохранении — один раз глобально (`SaveManager.InitializeGlobalDefinitionContext`
  `0x060000C4`, `_definitionContext` кэшируется на весь процесс).
  `SaveManager.Load` не обёрнут в try/catch до `LoadContext.Load`, так
  что коллизия ID проявляется как жёсткий сбой загрузки/сохранения, а не
  тихая порча. Это делает подбор свободного диапазона **обязательным
  требованием**, а не оптимизацией.
- Известные занятые base-диапазоны в текущей установке (декомпилировано):
  `TaleWorlds.Core` — 10000; `TaleWorlds.ObjectSystem` — 10000;
  `TaleWorlds.CampaignSystem` — 330000 (классы 3..~300, структуры
  1001+, интерфейсы 3001+, enum 2001+); `SandBox` — 33231 и отдельные
  behavior-дефинеры (например 1087000); `StoryMode` — 320000;
  `NavalDLC` — 520000 и 612504; у behavior-дефинеров DLC — собственные
  абсолютные base (1087000 и т.п.).

### 2.4. Рекомендуемый диапазон проекта

Зафиксировать за WarAndEconomy **базу `612600`** (constructor
`SaveableTypeDefiner(612600)`), локальные id 1..99 для классов/структур/
enum/контейнеров первого сценария. Обоснование:

- база «большим числом» вне занятых диапазонов игровых модулей
  (33xxxx/52xxxx/3xxxxxx) и в зоне, которую документация рекомендует
  для модов (`2_333_000` в доктесте);
- не пересекается ни с одним проверенным base этой установки;
- запас до 612699 покрывает этап 2 и близкие этапы; при расширении —
  следующий отдельный базовый блок, а не «хвост» чужого диапазона.

Диапазон **задокументировать в этом разделе** и не переиспользовать
ни для legacy-прототипа, ни для будущих механик без явного решения.

## 3. Как сериализуются списки, вложенные слоты и ссылки

### 3.1. Модель графа (проверено по коду SaveSystem)

- Сохранение обходит граф от корня (`SaveContext.CollectObjects`,
  `0x060001DF`): каждый посещённый **класс** становится отдельной
  записью объекта (`_childObjects`), каждый **контейнер** — записью
  контейнера; ссылки на классы сохраняются как **целый индекс**
  (`VariableSaveData.SaveTo`, `SavedMemberType.Object` →
  `writer.WriteInt(objectId)`), строки — индекс строковой таблицы,
  enum — SaveId типа + **имя члена** (`Enum.Parse` при загрузке),
  basic-типы — сериализатором типа.
- Структура без своей регистрации (`TypeDefinition == null`) не
  сериализуется молча: `VariableSaveData.InitializeData` (`0x06000216`)
  печатает `"Cant find definition for: {0}"` и
  `Debug.FailedAssert`. Значит **каждый** собственный struct/enum/класс
  и **каждый** используемый generic-контейнер должны быть зарегистрированы.
- При загрузке ссылки восстанавливаются по индексу
  (`VariableLoadData.GetDataToUse` → `Context.GetObjectWithId(id).Target`),
  контейнеры — по индексу контейнера
  (`ContainerLoadData.Read`/`FillObject`).
- Вложенные структуры (наш случай — слоты комплекта внутри записи
  бойца) сериализуются рекурсией `ObjectSaveData.GetChildObjectFrom`
  (`0x060001CA`): struct-член раскладывается на свои члены, class-члены
  добавляются в граф как отдельные объекты. Вложенный список слотов
  работает так же, как любой другой контейнер — при регистрации типа
  списка и его элемента.

### 3.2. Ссылки на игровые объекты

- `Settlement`, `ItemObject`, `ItemModifier`, `CharacterObject`
  (через `BasicCharacterObject`), `Clan`, `Kingdom` — наследники
  `MBObjectBase` со `[SaveableProperty(1)] StringId` и
  `[SaveableProperty(2)] MBGUID Id` (проверено: `MBObjectBase`,
  `Settlement : MBObjectBase`, `ItemObject : MBObjectBase`,
  `BasicCharacterObject : MBObjectBase`). Ссылка на них — обычная
  ссылочная запись в графе; сама сущность сохраняется один раз и
  разделяется всеми ссылками.
- `PartyBase` — **не** `MBObjectBase` (проверено:
  `BaseType = System.Object`), но зарегистрирован как класс
  (`AddClassDefinition(typeof(PartyBase), 77)` в campaign-дефинере) и
 сохраняется штатно; строковая идентичность — `PartyBase.Id`
  (`0x06002D08`): `MobileParty.StringId` либо `Settlement.StringId`.
  Для контрольных строк (план §6.3 «ссылки + контрольные строковые ID»)
  использовать именно `PartyBase.Id`, не индекс и не GUID.
- `EquipmentElement` (`TaleWorlds.Core`) — уже зарегистрированная
  **структура** (`SaveableCoreTypeDefiner.DefineStructTypes`, id 1011)
  с сохраняемыми `[SaveableProperty(1)] Item (ItemObject)`,
  `(2) ItemModifier`, `(3) IsQuestItem`. Поле `CosmeticItem` **не**
  аннотировано и в сейв не попадает — для боевых слотов это приемлемо
  (косметика вне охвата), но зафиксировать как ограничение.
  `EquipmentElement.IsEqualTo` (`0x060005EB`) сравнивает только
  `Item`/`ItemModifier` — совпадает с моделью `ItemStackKey` плана.
- `ItemRoster`/`TroopRoster` — зарегистрированные классы (91/93);
  `TroopRosterElement` — структура (CampaignSystem 1005) с
  `[SaveableField(4)] Character` (ссылка на `CharacterObject`).
- `CampaignTime` — структура (1001) с `[SaveableField(2)] _numTicks`
  (long); «сейчас» — `CampaignTime.Now` →
  `Campaign.Current.MapTimeTracker.NumTicks` (проверено:
  `get_CurrentTicks` `0x06001060`). Для `StartedAt`/`DueAt` цикла
  подходит `CampaignTime` без системных часов (требование §6.5 плана).

### 3.3. Следствия для модели данных этапа 2

- Сохранять **список** записей бойцов можно как `List<...>` при
  регистрации `ConstructContainerDefinition(typeof(List<...>))` и типа
  элемента; либо (проще для прототипа) как плоский набор полей/ключей
  через `SyncData` — путь legacy-прототипа уже это проверяет.
- `EquipmentElement` в сохраняемых слотах использовать как есть: он
  сам содержит ссылку на `ItemObject`/`ItemModifier`; отдельный DTO
  «предмет+модификатор» (`ItemStackKey`) нужен для логики, но в сейв
  можно класть и пару строковых ID, и живой `EquipmentElement` — при
  выбору варианта важно **не дублировать собственность** (§7.1
  плана): `EquipmentElement` в слоте и есть физическая вещь.
- JSON-альтернатива (доктесты savesystem) для ссылок на игровые классы
  **непригодна** (документация прямо запрещает `Hero`/`MBGUID`-классы
  внутри JSON) — для цепочки с `Settlement`/`PartyBase`/`CharacterObject`
  единственный штатный путь — `SaveableTypeDefiner` + ссылки в графе.

## 4. Порядок загрузки и момент доступности ссылок

Проверенная последовательность (декомпилировано):

```text
SandBoxGameManager.DoLoadingForGameManager (SandBox, 0x06000115)
  └─ MBGameManager.LoadModuleData(true) → нативная загрузка сейва
  └─ Game.LoadSaveGame (TaleWorlds.Core, 0x06000780):
       1. MBSaveLoad.OnStartGame(loadResult)
       2. MBObjectManager.Init()            // НОВЫЙ менеджер на кампанию
       3. Game.RegisterTypes(...)          // регистрация типов игры И модулей
       4. loadResult.InitializeObjects()   // LoadInitializationCallbacks:
                                            //   MBObjectBase.OnBeforeLoad →
                                            //   TryRegisterObjectWithoutInitialization
       5. MBObjectManager.ReInitialize()
       6. loadResult.AfterInitializeObjects() // LateLoadInitializationCallbacks
       7. game.BeginLoading(...)
  └─ Game.Current.DoLoading() → Campaign.DoLoadingForGameType
       └─ InitializeFirstStep: CurrentGame.Initialize()
            └─ Campaign.OnInitialize (0x06000325):
                 - CampaignTime.Initialize()          // время до SyncData
                 - SavedCampaign: InitializeDefaultCampaignObjects
                 - SandBoxManager.OnCampaignStart → RegisterSubModuleObjects
                   (модуль мода может грузить свой XML)
                 - InitializeCampaignBehaviors + LoadBehaviorData
                   → SyncData каждого поведения (данные мода уже читаются)
                 - InitializeCampaignObjectsOnAfterLoad
                   → CampaignObjectManager.InitializeOnLoad (списки Settlement/
                     MobileParty/Clan/Kingdom)
       └─ PostInitializeFourthState (SavedCampaign):
            - OnDataLoadFinished (списки городов/деревень, тикеры, события)
            - CalculateCachedValues / CalculateCachedStatsOnLoad
            - Campaign.OnGameLoaded (0x060002D3):
                PreAfterLoad/AfterLoad всех типов; CampaignEventDispatcher
                .OnGameEarlyLoaded → OnGameLoaded (события поведениям)
```

Выводы для R6:

1. **Типы модуля регистрируются до десериализации объектов**
   (`Game.RegisterTypes` → `gameManager.RegisterSubModuleTypes` →
   `MBSubModuleBase.RegisterSubModuleTypes`, вызывается из
   `Game.RegisterTypes` `0x0600078F`). Это согласуется с R3: регистрация
   `wae_town_smithy` в `SubModule.OnGameStart`/`RegisterSubModuleTypes`
   происходит до разбора ссылок сейва.
2. **В `SyncData` ссылок на игровые объекты ещё может не быть**:
   `LoadBehaviorData` выполняется **до** `InitializeCampaignObjectsOnAfterLoad`
   и до `CampaignObjectManager.InitializeOnLoad`. Сами ссылки на
   `MBObjectBase` к этому моменту уже созданы и зарегистрированы
   (`InitializeObjects` шагом раньше), но кэшированные списки campaign
   (`Settlement.All`, `MobileParty.MainParty`-структуры и т.п.) — ещё нет.
   Практическое правило: **в `SyncData` только читать/писать свои
   данные и валидировать наличие ссылок** (`_owner != null`,
   `_troop.Item != null` и т.п. — как уже делает legacy-прототип),
   но не обращаться к кэшированным спискам и не изменять кампанию.
3. Проверка ссылок и «оживление» сценария — после загрузки:
   `CampaignEvents.OnGameLoadedEvent` (стреляется в
   `Campaign.OnGameLoaded`, после `AfterLoad` всех типов) или дневной
   тик. Просроченный цикл завершает обычный координатор, не `SyncData`
   (требование §6.6 плана — подтверждается механикой движка).
4. `MBObjectManager` пересоздаётся на каждую кампанию
   (`MBObjectManager.Init`, `0x0600003A`, вызывается и из `CreateGame`,
   и из `LoadSaveGame`): регистрация типов повторно не нужна и
   безопасна; дедуп экземпляров по `StringId` делает
   `ObjectTypeRecord.RegisterObject` (`0x060000CD`) — повторная
   регистрация того же `StringId` возвращает существующий экземпляр.
5. При **новой** игре путь другой: `Campaign.OnNewCampaignStart` →
   behaviors регистрируются через `AddCampaignBehaviorManager` +
   `OnAfterCampaignStart`, `SyncData` при новой игре не вызывается —
   поля поведения должны быть корректны по умолчанию (пустое состояние),
   что legacy-прототип уже соблюдает.

## 5. Сохранение через SyncData: что можно и чего нельзя

### 5.1. Разрешено в `SyncData`

- Читать/писать primitive, string, `EquipmentElement`, свои
  сериализуемые классы/структуры и контейнеры (после регистрации).
- Считать `found`-счётчик ключей и диагностировать неполные данные
  (паттерн `EquipmentPrototypeCampaignBehavior.SyncData` `0x...` и
  его тесты) — он соответствует поведению `BehaviorSaveData.SyncData`
  (`0x06004ED2`: при загрузке отсутствующий ключ → `false`).
- Сбрасывать неперсистентное (debug-флаг, runtime-окна, `_mission`,
  агент-снимки) при `IsLoading` — как уже делает боевое поведение
  (`EquipmentBattleCampaignBehavior.SyncData`: `_mission = null`,
  очистка `_agents`).

### 5.2. Запрещено в `SyncData` (следствия плана §6.6)

- Запуск/завершение производства, доставка, «исправляющая» выдача —
  `SyncData` вызывается и при сохранении, и при загрузке; любые мутации
  Кампании здесь недетерминированы и нарушат идемпотентность.
- Изменение `ItemRoster`/`MemberRoster`/денег — граф сейва ещё
  достраивается, а при сохранении это исказит снимок.
- Расчёт «догоняющего» прогресса цикла — время кампании
  (`CampaignTime.Now`) на момент загрузки уже валидно, но завершение
  просроченного цикла должен делать координатор после загрузки
  (§4 выше), иначе загрузка самовольно меняет состояние.

### 5.3. Идемпотентность повторного чтения

- `SyncData` при загрузке вызывается один раз на кампанию
  (`LoadBehaviorData` обходит поведения один раз), но повторные вызовы
  диагностики/отчёта не должны мутировать — проверенные правила:
  - все read-команды (`wae.chain_status`, `wae.chain_check`, отчёты)
    работают только на снимках;
  - мутации только через общие сервисы с защитой повторного входа
    (`_isMutating`-паттерн legacy-прототипа, `CanMutate`);
  - `LastMutationId`/`CompletionApplied` (план §6.2/§6.5) — защита от
    повторного commit той же операции.
- Сохранение **асинхронно** (`SaveHandler.SaveTick` `0x060013DF` →
  `CampaignEventDispatcher.OnBeforeSave` → `OnBeforeSaveEvent` →
  `CampaignBehaviorManager.OnBeforeSave` `0x06003D94` →
  `SyncData` всех behaviors → `MBSaveLoad.Save*` →
  `Game.SaveAux` `0x06000783` → `SaveManager.Save`). Вывод: между
  вызовом `SyncData` и фактической записью на диск идёт время —
  внутри операции изменения состояние менять нельзя (согласуется с
  §8.4 плана «не делать autosave внутри операции»).

## 6. Собственный `BuildingType` и его сохранение (связка с R3)

- `BuildingType` — `MBObjectBase`, зарегистрирован типом 23U
  (`Campaign.OnRegisterTypes` `0x0600032D`); экземпляры хранятся в
  `Town.Buildings` как `Building` (класс, TypeSaveId 330013, поля
  `buildingType/currentLevel/hitpoints/...` — автогенерация).
- Собственный класс `wae_town_smithy` — **подкласс `BuildingType`**,
  которому нужен собственный `RegisterType<T>` с уникальным `typeId`
  (`MBObjectManager.RegisterType<T>` `0x0600003E`, `T : MBObjectBase`,
  поиск записей идёт строго по `ObjectClass == typeof(T)`).
  В кампании игровые `typeId` заняты 2..65 (`Game.RegisterTypes`
  `0x0600078F`: 2,3,4,6..14,50..53; `Campaign.OnRegisterTypes`:
  14..27,30..32,35..40,42,43,53,56..60,62..65). Свободные в пределах
  `uint`: например **90U** (ниже `MaxRegisteredTypes = 256`
  записей, `get_MaxRegisteredTypes` `0x0600003D`; число *записей*
  типов, не id). Занятость 90U в других модулей этой установки не
  обнаружено; зафиксировать в R3-реализации.
- `MBGUID` упаковывает `typeId` в старшие 6 бит
  (`MBGUID(uint objType, uint subId)`, `0x06000005`: `(objType << 26) |
  subId`, `subId ≤ 2^26-1`), а `MBObjectManager.GetObject(MBGUID)`
  (`0x06000052`) ищет запись по `TypeNo`. Дубликат `typeId` у двух
  разных типов сделал бы GUID-ссылки неоднозначными — ещё одна причина
  зафиксировать id один раз и не менять.
- Загрузка ссылок на собственный тип: `MBObjectBase.OnBeforeLoad`
  (`0x06000029`, `[LoadInitializationCallback]`) регистрирует
  загруженный экземпляр в менеджере **только если его тип зарегистрирован**
  (`TryRegisterObjectWithoutInitialization` `0x06000046` — при
  незарегистрированном типе `FailedAssert` и регистрация не
  выполняется). Вывод: если модуль выключен/тип не зарегистрирован, сейв
  с зданием кузни не загрузится штатно — поведение мода должно это
  диагностировать (не «чинить» молча). Это остаток игровой приёмки R3.
- Экземпляр `wae_town_smithy` создаётся подготовкой в `Town.Buildings`
  (R3) и сохраняется штатно как `Building`; при загрузке находится по
  Town + BuildingType, а не строится заново (план §13.1 п.10).

## 7. Итог R6

Проверено статически:

- [x] **Регистрация собственных сохраняемых классов/контейнеров**:
      собственный неабстрактный `SaveableTypeDefiner` в сборке мода
      находится движком автоматически (`DefinitionContext.CollectTypes`
      `0x0600032B`); регистрация контейнеров —
      `ConstructContainerDefinition` в `DefineContainerDefinitions`;
      поля — `[SaveableField]/[SaveableProperty]` с локальными id.
      Отдельного `RegisterSyncData`-подобного API нет.
- [x] **Свободный диапазон type IDs**: база `612600` зафиксирована
      (§2.4) с перечнем занятых игровых/DLC диапазонов и механизмом
      коллизий (`Dictionary.Add` → исключение при дубле TypeSaveId).
      Отдельный `typeId` `90U` для класса `wae_town_smithy`
      (связка с R3).
- [x] **Списки, вложенные слоты, ссылки**: `List<T>`/контейнеры
      сериализуются через `ContainerSaveId` с авто-регистрацией
      `MBList`/`MBReadOnlyList`; вложенные структуры — рекурсией
      `ObjectSaveData.GetChildObjectFrom`; ссылки на `PartyBase`
      (класс 77), `Settlement`/`CharacterObject`/`ItemObject`/
      `ItemModifier` (`MBObjectBase`) — индексами графа;
      `EquipmentElement` уже зарегистрирован (Core 1011), его
      `CosmeticItem` не сохраняется; строковая идентичность партии —
      `PartyBase.Id`.
- [x] **Момент доступности ссылок после загрузки**: типы модуля
      регистрируются до десериализации (`Game.RegisterTypes` →
      `RegisterSubModuleTypes`); `SyncData` выполняется до
      инициализации кэшированных списков кампаний — в `SyncData`
      только чтение/запись своих данных и проверка ссылок, «оживление»
      сценария — на `OnGameLoadedEvent`/тике.
- [x] **SyncData только чтение/запись**: подтверждено механикой
      движка (двойной вызов при save/load, асинхронная запись после
      `OnBeforeSave`); мутации кампании в `SyncData` запрещены —
      согласуется с §6.6 и §8.4 плана.
- [x] **Идемпотентность повторного чтения**: `found`-счётчик ключей,
      сброс неперсистентного при загрузке, `_isMutating`-защита и
      `LastMutationId` — существующие паттерны прототипа достаточны;
      read-команды работают только на снимках.

Остаток для игры (приёмка R6/P3):

- фактический round-trip сейва с заполненным реестром записей бойцов и
  полным комплектом слотов (`EquipmentElement` с модификаторами) через
  нативный сериализатор — тестовый `IDataStore` это не доказывает;
- round-trip сейва с `wae_town_smithy` (здание в `Town.Buildings`,
  сохранение/загрузка `Building`+`BuildingType`);
- поведение при загрузке сейва **без мода** (незарегистрированный тип —
  `FailedAssert`/сбой загрузки) и при выключенном режиме — диагностика,
  не «починка»;
- проверка, что два поведения с разными `StringId` не конфликтуют в
  `CampaignBehaviorDataStore` и что fallback `Contains(name)` не
  срабатывает между legacy- и first-chain-поведениями (разные имена
  классов гарантируют отсутствие подстроки — проверить в игре);
- фактическое разрешение ссылок `PartyBase`/`Settlement`/`CharacterObject`
  в `SyncData` загруженной кампании и корректность `CampaignTime.Now`
  после загрузки.
