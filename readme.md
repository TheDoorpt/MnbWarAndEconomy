# WarAndEconomy

Каркас нового мода для Mount & Blade II: Bannerlord на основе `MnbModClanReview`.
Механики, патчи, интерфейс лояльности и тесты старого мода не перенесены.

## Что подготовлено

- Решение и C#-проект `WarAndEconomy`, пространство имён `WarAndEconomy`.
- Целевые платформы .NET Framework 4.7.2 и .NET 6, C# 10, nullable-анализ, x64.
- Зависимости Harmony, UIExtenderEx и ButterLib из исходного проекта.
- Точка входа `project_code/SubModule.cs` с регистрацией будущих патчей и UI-расширений.
- Манифест `_Module/SubModule.xml`, скрипт установки и задача сборки VS Code.
- Целевая версия — Bannerlord 1.5.7. Для первого прототипа подготовлено
  [исследование точек вмешательства](docs/research/individual_equipment_hooks_1.5.7.md).
- Реализована подготовительная часть прототипа: две постоянные записи,
  резерв разных мечей с модификаторами из инвентаря, возврат резерва
  и команды `wae`. Автоматическая выдача в бою **ещё не включена**.
  [Охват и ручная проверка](docs/works/individual_troop_equipment.md#подготовительный-кодовый-рубеж).
- Добавлены автономные xUnit-тесты настоящего кода подготовки, компенсации
  инвентарных изменений и контракта `SyncData` без запуска игры.

## Сборка

Нужны .NET SDK и установленный Bannerlord. Переменная `BANNERLORD_GAME_DIR`
должна указывать на каталог игры. Если она не задана, используется путь исходного проекта:
`D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord`.

Откройте `WarAndEconomy.sln` в Visual Studio либо выполните из каталога проекта:

```powershell
dotnet restore
dotnet build --no-restore
```

Обычная сборка **не устанавливает мод и не запускает игру**.
При сборке решения результат находится в `bin/x64/Debug/net472/WarAndEconomy.dll`
и `bin/x64/Debug/net6.0/WarAndEconomy.dll`.

## Тесты

Нужны также .NET 8 x64 и игровые управляемые DLL по тому же пути.
Тесты не запускают Bannerlord и не устанавливают мод.

```powershell
dotnet test tests/WarAndEconomy.Tests/WarAndEconomy.Tests.csproj --no-restore -p:SkipModInstall=true -p:Platform=x64
```

Проверки контракта сохранения используют тестовый `IDataStore`;
реальное сохранение/загрузка кампании ещё требуют проверки в игре.
Подробные команды и ограничения — в [правилах разработки](docs/development_rules.md).

## Установка в игру

Для Steam/GOG/Epic:

```powershell
dotnet build WarAndEconomy.csproj -f net472 -p:SkipModInstall=false
```

Мод будет подготовлен в `dist/WarAndEconomy` и скопирован в
`<каталог игры>/Modules/WarAndEconomy`. Игра автоматически не запускается.
Скрипт заменяет одноимённые файлы только этого модуля.
Для Microsoft Store используйте `-f net6.0` и укажите соответствующий каталог игры
и `-p:GameBinariesFolder=Gaming.Desktop.x64_Shipping_Client`.

Harmony, ButterLib и UIExtenderEx должны быть отдельно установлены в игре.
Список игровых модулей в манифесте сохранён из исходного проекта.

## Документация

- [Концепция и исходные идеи](docs/concept.md)
- [Заметки по проекту](docs/project_notes.md)
- [Планы](docs/plans.md)
