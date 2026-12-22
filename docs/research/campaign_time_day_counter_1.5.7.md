# Счётчик дней кампании: ElapsedDaysUntilNow и CampaignStartTime (1.5.7)

Дата: 2026-12-22. Контекст: игровая приёмка T04 (первая отправка жителей
деревни Marathea). Исследование кода игры и поведение мода в кампании.

## Наблюдение в игре

Все записи трейса загрузки/производства за несколько игровых дней показывали
`day 0`:

```
Production observation: 11 iron in 'village_EN1_1', remainder 66, day 0.
Shipment 1 reserved 1 iron on carrier villager_empire_template_870 on day 0.
Shipment 1 left village_EN1_1 on day 0.
```

При этом строки `loadedDay=/departedDay=` в отчёте отсутствовали (они печатаются
только при `_loadedDay > 0`), а campaign-время шло нормально (Summer 4 → Summer 8).

## Причина

`VillagerSupplyCampaignBehavior.CurrentDay()` и
`TownSmithyCampaignBehavior.CurrentDay()` читали:

```csharp
CampaignTime.Now.ElapsedDaysUntilNow
```

`ElapsedDaysUntilNow` — интервал **от момента-получателя до текущего момента**.
У `CampaignTime.Now` получатель совпадает с «сейчас», поэтому значение всегда 0.
Правильный источник — время старта кампании:

```csharp
Campaign.Current.Models.CampaignTimeModel.CampaignStartTime.ElapsedDaysUntilNow
```

## Проверка в 1.5.7

Рефлексия `TaleWorlds.CampaignSystem.dll` (bin Win64_Shipping_Client):

- у `Campaign` свойства `CampaignStartTime` **нет** (есть только `Models`,
  `CurrentTime`, `TimeControlMode` и т.п.);
- `CampaignTimeModel` (`ComponentInterfaces`) содержит `CampaignStartTime`
  (тип `CampaignTime`), а также `SunRise`, `SunSet`, `HoursInDay` и др.;
- путь доступа: `Campaign.Current.Models.CampaignTimeModel.CampaignStartTime`;
- строка `CampaignStartTime` присутствует в DLL, член `Campaign` — нет,
  что согласуется с ошибкой компиляции CS1061 при наивном
  `Campaign.Current.CampaignStartTime`.

Внешние источники (bannerlordmodding.lt, TAOM, гист с формулой инфляции
цен) подтверждают паттерн `CampaignStartTime.ElapsedDaysUntilNow` как
штатный способ «дней от старта кампании», переживающий save/load.

## Влияние

- Трейс и `loadedDay`/`departedDay`/`_producedDay` были всегда 0 —
  диагностика не различала дни. На состояние кампании и резервирование
  величина не влияла (день — только метка в отчётах).
- Исправлено в обоих behavior: явные null-проверки `Campaign.Current`,
  `Models`, `CampaignTimeModel`; при отсутствии модели — 0.

## Ограничения проверки

Юнит-тест невозможен: метод зависит от `Campaign.Current` (реальный мир);
правила запрещают фиктивную кампанию. Проверка — игровая: после фикса
трейс следующих событий должен показывать реальные дни от старта кампании.
