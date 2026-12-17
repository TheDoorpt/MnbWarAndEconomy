# Проверка Bannerlord.GABS для Bannerlord 1.5.7

Дата: 2026-12-02.

Последующая настройка завершена: порт установлен, MCP подключён,
проверены главное меню, скриншот и переход по UI в живой игре.
Результаты и инструкции — в [руководстве MCP](../bannerlord_mcp.md).
Ниже сохранён первоначальный аудит до установки и запуска.

## Вывод

Форк [bennyz/Bannerlord.GABS](https://github.com/bennyz/Bannerlord.GABS)
близок к совместимости с установленной Bannerlord 1.5.7, но не готов
к использованию без адаптации. Экспериментальная сборка против настоящих
игровых DLL проходит после включения существующих веток API 1.5.3
и одной замены вызова строкового API для .NET Framework 4.7.2.

**Это подтверждение компиляции и отдельных автономных проверок,
не подтверждение работоспособности в игре.** Bannerlord не запускался,
мод и MCP-сервер не устанавливались, сохранения и настройки игры не менялись.

## Исходники и среда

- Проверенный коммит: `34e113e6a4c35af2505698bb0afcdaff09ab9c48`.
- Скачанная рабочая копия:
  `C:\Users\nikita\AppData\Local\Temp\opencode\bannerlord-gabs-compat-20261202`.
- `src/Bannerlord.GABS/supported-game-versions.txt` форка:
  `v1.5.3`, `v1.4.8`.
- Версия проекта форка: `1.1.0`.
- Игра: `D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord`.
  Версия `v1.5.7` подтверждена `Modules/Native/SubModule.xml`.
- .NET SDK: `9.0.306`, MSBuild `17.14.28`.
- Игровая сборка проверялась для `net472`, `Beta_Debug`, `x64`.
- NuGet-пакет `Bannerlord.ReferenceAssemblies` отключён:
  ссылки направлены на установленные игровые DLL из `bin` и официальных модулей.
- Использовались NuGet-зависимости форка, включая Lib.GAB `0.1.0`,
  Harmony `2.4.2`, ButterLib `2.11.0`, MCM `5.12.1`.
  Бинарная совместимость с установленными более новыми зависимостями
  в игровом процессе отдельно не проверена.

## Результаты сборок

| Эксперимент | Результат |
| --- | --- |
| Исходный C# форка, целевая версия `v1.5.7`, без дополнительных символов | 29 ошибок, 16 предупреждений |
| Тот же код, дополнительно определён `v153` | 1 ошибка, 14 предупреждений |
| `v153` и замена `Contains` на `IndexOf` | 0 ошибок, 15 предупреждений |

В первой строке «исходный» относится к C#-исходникам: конфигурация сборки
для всех экспериментов специально направлена на локальную игру и `net472`,
а установка отключена. Это не запуск стандартной сборки форка для 1.5.3.

Многочисленные `#if`/`#elif` перечисляют версии до `v153`, но не `v157`.
Без включения актуальных веток выбираются устаревшие API: передвижение
отрядов, сила королевства, потери, события героев и доступ к Gauntlet UI.
Для эксперимента использован дополнительный символ `v153`, без массового
редактирования исходников. В полноценном порте следует явно добавить 1.5.7
в соответствующие условия, а не выдавать игру за версию 1.5.3.

Единственная функциональная правка скачанного C#:

```diff
- return screenName != null && screenName.Contains("Loading", StringComparison.OrdinalIgnoreCase);
+ return screenName != null && screenName.IndexOf("Loading", StringComparison.OrdinalIgnoreCase) >= 0;
```

Файл: `src/Bannerlord.GABS/Tools/CoreTools.cs`, метод `WaitForState`.
Изменённый файл обработан `dotnet format --include`.
Остальные изменения его diff — кодировка/конец файла после форматирования.

В успешной сборке остались исходные предупреждения:
10 `CS1066`, 4 `CS8604` и одно предупреждение SDK о несуществующем
каталоге установки. Последнее ожидаемо: это намеренная защита от установки.
Nullable-предупреждения находятся в `GauntletUITools.cs`
и `PartyTools.CompanionParty.cs`; в рамках проверки они не исправлялись.

Артефакт в скачанной копии:
`src/Bannerlord.GABS/bin/x64/Beta_Debug/net472/Bannerlord.GABS.v1.5.7.dll`.
Это экспериментальная DLL, а не подготовленный установочный пакет.

## Проверки без игры

### Транспорт

Исходный `tests/TransportRegression` требует `net10.0`;
с установленным SDK он не собирается (`NETSDK1045`).
SDK и среды выполнения .NET 10 не устанавливались.

Для проверки создан отдельный `compat/TransportRegression.Net8.csproj`.
Он подключает исходный `Program.cs` теста и настоящий
`GabpDisconnectPatch.cs` через `Compile Include`, без копирования логики.
Пакеты Lib.GAB и Harmony оставлены в исходных версиях.

Запуск:

```powershell
dotnet run --project compat/TransportRegression.Net8.csproj -c Release --no-launch-profile
```

Все 4 случая прошли:

- `connected`;
- `already-disconnected`;
- `disconnect-during-write`;
- `socket-error`.

Это проверка патча транспорта на .NET 8, не игровой проверки на .NET Framework.

### Метаданные игрового API

Скрипт `compat/Inspect-GameMetadata.ps1` использует reflection-only loading,
не вызывает игровые методы и не загружает нативный движок для выполнения.
В установленных DLL найдены:

- `GauntletLayer._movieIdentifiers`;
- `CommandLineFunctionality.AllFunctions`;
- `MBSaveLoad.ActiveSaveSlotName` — свойство;
- `GameMenuManager.RunConsequenceOfVirtualMenuOption(MenuContext, int)`.

Проверка частичная: она не доказывает корректность всех reflection-вызовов,
Harmony-патчей и работы UI во время кампании.

## Защита от автоматической установки

Проверены файлы SDK `Bannerlord.BUTRModule.Sdk/1.1.0.129`.
Одного `DisableModuleCopy=true` недостаточно как общей гарантии:
у `CopyBinariesWindows`, `CopyBinariesWindowsStore`, `CopyModule`
есть независимые `AfterTargets="PostBuildEvent"`.

Для проверки:

- `GameFolder` направлен в несуществующий каталог внутри временной копии;
- `DisableModuleCopy=true`;
- `BuildForWindows=false`;
- `BuildForWindowsStore=false`;
- `ExtendedBuild=false`.

Созданные в корне временной копии `Directory.Build.props` и
`Directory.Build.targets` задают `net472`, локальные игровые ссылки
и защитные настройки. Они не добавлялись в WarAndEconomy.

Воспроизводимая команда из корня скачанной копии после указанной правки:

```powershell
dotnet build src/Bannerlord.GABS/Bannerlord.GABS.csproj --no-restore -c Beta_Debug `
  -p:Platform=x64 -p:OverrideGameVersion=v1.5.7 -p:CompatUse153Branches=true `
  -p:DisableReferenceAssemblies=true -p:DisableModuleCopy=true `
  -p:BuildForWindows=false -p:BuildForWindowsStore=false -p:ExtendedBuild=false `
  -p:GameFolder=C:/Users/nikita/AppData/Local/Temp/opencode/bannerlord-gabs-compat-20261202/nonexistent-deployment
```

Для первого восстановления использовать те же свойства с `dotnet restore`
вместо `dotnet build --no-restore`. Команда предполагает наличие созданных
временных `Directory.Build.*`, это не универсальная команда для чистого форка.
Логи трёх сборок сохранены в корне временной копии как `compat-*-build.log`.

## Особенности этой установки

В Steam Workshop уже найдены:

| Модуль | Версия |
| --- | --- |
| Harmony | `v2.4.2.248` |
| UIExtenderEx | `v3.0.3` |
| ButterLib | `v2.12.0` |
| MCM | `v5.13.1` |

Они находятся в `steamapps/workshop/content/261550`, а не в `Modules`.
Стандартный `launch-bannerlord.ps1` форка проверяет наличие зависимостей
только в `Modules`, поэтому в текущем виде для нашей установки не подходит.
Также он по умолчанию требует `Bannerlord.CalradicExchange`
(есть выключатель `WithoutCalradicExchange`), не включает WarAndEconomy
и изменяет `safely_exited` в пользовательском конфиге.
Этот скрипт не запускался.

Команда `gabs` не найдена в PATH. MCP-сервер GABS в рамках проверки
не скачивался и не подключался.

## Что остаётся до использования

1. Оформить явную поддержку 1.5.7 и безопасную сборку без автоустановки.
2. Подготовить запуск с Workshop-зависимостями и WarAndEconomy,
   без обязательного Calradic Exchange и скрытой правки настроек.
3. Согласовать установку модуля и подключение MCP-сервера.
4. Отдельно получить разрешение на запуск игры и проверить подключение,
   чтение состояния, команды `wae`, UI, скриншоты, сохранение и загрузку
   на выделенной тестовой кампании.

Эти пункты — предложения следующих проверок, не выполненные работы.

## Дополнение после установки: экран титров

При игровой проверке `ui/click_widget` с текстом `Credits` успешно открыл
`GauntletCreditsScreen`, но `ui/get_screen` вернул ноль кнопок.
В dnSpy просмотрен
`TaleWorlds.MountAndBlade.ViewModelCollection.Credits.CreditsVM`
из `TaleWorlds.MountAndBlade.ViewModelCollection`, TypeDef `0x02000083`.
Класс содержит `ExitKey` и `ExitText`, но собственного метода-команды
выхода не объявляет. Механизм обработки горячей клавиши самим экраном
в этом исследовании не изучался. Поэтому наличие доступа к ViewModel
нельзя считать гарантией управления любым экраном без клавиатурного ввода.
Проверка завершена штатной остановкой игры через GABS.
