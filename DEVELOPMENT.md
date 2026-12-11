# Розробка CL Launcher

## Підготовка

- Встановіть Git і [.NET SDK 10.0](https://dotnet.microsoft.com/download/dotnet/10.0) для збірки та запуску лаунчера.
- Для повного прогону тестів також встановіть [.NET 8 Runtime](https://dotnet.microsoft.com/download/dotnet/8.0). Проєкт `CL.Core.Tests` запускає тести на .NET 8 і .NET 10, а `CL.Benchmarks.Tests` — на .NET 10.
- Для ручної перевірки запуску Minecraft використовуйте версію Java, сумісну з вибраною версією гри.

З кореня репозиторію перевірте встановлені компоненти та відновіть пакети NuGet.

```sh
dotnet --list-sdks
dotnet --list-runtimes
dotnet restore CL.Crossplatform.sln
```

`CL.Crossplatform.sln` містить усі проєкти. Для запуску графічного лаунчера вибирайте `CL.Avalonia`. Спільна логіка розміщена в `CL.Core`, а розмітка інтерфейсу — у файлах `.axaml` у `CL.Avalonia/Views/`.

### Збірка, запуск і тести з термінала

```sh
dotnet build CL.Crossplatform.sln -c Release
dotnet run --project CL.Avalonia -c Debug
dotnet test CL.Crossplatform.sln -c Release
```

Для швидкої перевірки лише на .NET 10 запустіть `dotnet test CL.Crossplatform.sln -c Release -f net10.0`.

### Символи налагодження для точок зупину

У `CL.Avalonia` та `CL.Core` генерацію символів вимкнено навіть у конфігурації `Debug`. Щоб налагоджувати ці проєкти з точками зупину, тимчасово додайте цей блок перед кінцевим `</Project>` у [CL.Avalonia.csproj](CL.Avalonia/CL.Avalonia.csproj) та [CL.Core.csproj](CL.Core/CL.Core.csproj).

```xml
<PropertyGroup Condition="'$(Configuration)' == 'Debug'">
    <DebugSymbols>true</DebugSymbols>
    <DebugType>portable</DebugType>
</PropertyGroup>
```

Перезберіть рішення в конфігурації `Debug`. Для першої перевірки поставте точку зупину в методі `Main` у `CL.Avalonia/Program.cs`. Використовуйте цей блок як локальне налаштування. Перед комітом приберіть доданий блок.

## 1. Visual Studio

1. **Встановлення на Windows.** Встановіть Visual Studio 2026 (18.0 або новішу). У **Visual Studio Installer** виберіть робоче навантаження **.NET desktop development** і перевірте наявність .NET SDK 10.0. [Сумісність SDK і Visual Studio](https://learn.microsoft.com/en-us/dotnet/core/porting/versioning-sdk-msbuild-vs)
2. **Відкриття рішення.** Через **File → Open → Project/Solution** відкрийте `CL.Crossplatform.sln`. Якщо пакети ще не відновлено, у **Solution Explorer** натисніть правою кнопкою на рішення й виберіть **Restore NuGet Packages**. Для збірки виберіть **Build → Build Solution**. [Відновлення пакетів NuGet](https://learn.microsoft.com/en-us/nuget/consume-packages/package-restore)
3. **Запуск і налагодження.** У **Solution Explorer** натисніть правою кнопкою на `CL.Avalonia` й виберіть **Set as Startup Project**. У верхній панелі виберіть `Debug`. Запустіть лаунчер через `Ctrl+F5` або натисніть `F5`, щоб запустити з налагоджувачем. Для точок зупину ввімкніть [символи налагодження](#символи-налагодження-для-точок-зупину). [Запуск проєкту C#](https://learn.microsoft.com/en-us/visualstudio/get-started/csharp/run-program)
4. **Тести.** Відкрийте **Test → Test Explorer** і виберіть **Run All**. Щоб запустити окремий тест, виберіть його й натисніть **Run Selected Tests** у контекстному меню. [Робота з Test Explorer](https://learn.microsoft.com/en-us/visualstudio/test/run-unit-tests-with-test-explorer)
5. **Розмітка й форматування.** За потреби встановіть **Avalonia for Visual Studio** через **Extensions → Manage Extensions**, щоб отримати підказки та попередній перегляд `.axaml`. У зміненому C#-файлі виконайте **Edit → Advanced → Format Document** (`Ctrl+K`, потім `Ctrl+D`). [Розширення Avalonia](https://docs.avaloniaui.net/docs/get-started/set-up-your-ide) · [Форматування у Visual Studio](https://learn.microsoft.com/en-us/visualstudio/ide/code-styles-and-code-cleanup)

## 2. JetBrains Rider

1. **Встановлення й відкриття.** Встановіть Rider із підтримкою .NET 10 на Windows, Linux або macOS. На стартовому екрані виберіть **Open** і відкрийте `CL.Crossplatform.sln`. Якщо Rider не знаходить SDK, перевірте **Settings → Build, Execution, Deployment → Toolset and Build → .NET CLI executable path** і вкажіть шлях до `dotnet`. [Підтримка .NET 10 у Rider](https://blog.jetbrains.com/dotnet/2025/11/11/csharp-14-language-features-in-resharper-and-rider-2025-3/) · [Налаштування інструментів збірки](https://www.jetbrains.com/help/rider/Settings_Toolset_and_Build.html)
2. **Пакети й збірка.** Якщо Rider не відновив пакети під час відкриття, скористайтеся **Tools → NuGet → NuGet Restore**. Потім виберіть **Build → Build Solution**. [Робота з NuGet у Rider](https://www.jetbrains.com/help/rider/Using_NuGet.html)
3. **Запуск і налагодження.** На верхній панелі виберіть конфігурацію `CL.Avalonia`. Якщо її немає, відкрийте **Run → Edit Configurations** і додайте конфігурацію типу **.NET Project** з проєктом `CL.Avalonia` та цільовим фреймворком `net10.0`. Для запуску натисніть **Run**, для налагодження у конфігурації збірки `Debug` — **Debug**. Для точок зупину ввімкніть [символи налагодження](#символи-налагодження-для-точок-зупину). [Конфігурація запуску .NET](https://www.jetbrains.com/help/rider/Run_Debug_Configuration_dotNet_Project.html)
4. **Тести.** Після збірки відкрийте вікно **Unit Tests**. У вкладці **Explorer** натисніть **Run All Tests** або запустіть потрібний тест через його контекстне меню. [Вікно Unit Tests](https://www.jetbrains.com/help/rider/Reference_Windows_Unit_Tests.html)
5. **Розмітка й форматування.** Для попереднього перегляду `.axaml` за потреби встановіть плагін **AvaloniaRider** через **Settings → Plugins → Marketplace**. Для зміненого C#-файлу виконайте **Code → Reformat Code**. Комбінація залежить від вибраної розкладки клавіш Rider. [Плагін AvaloniaRider](https://docs.avaloniaui.net/docs/get-started/set-up-your-ide) · [Форматування в Rider](https://www.jetbrains.com/help/rider/Enforcing_Code_Formatting_Rules.html)

## 3. Visual Studio Code

1. **Встановлення.** Встановіть Visual Studio Code на Windows, Linux або macOS. У розділі **Extensions** встановіть **C# Dev Kit** від Microsoft. Для підказок і попереднього перегляду `.axaml` за потреби встановіть **Avalonia for VSCode** від Avalonia Team. [Налаштування C#](https://code.visualstudio.com/docs/csharp/get-started) · [Розширення Avalonia](https://docs.avaloniaui.net/docs/get-started/set-up-your-ide)
2. **Відкриття й збірка.** Через **File → Open Folder** відкрийте корінь репозиторію. Дочекайтеся, поки **Solution Explorer** завантажить `CL.Crossplatform.sln`. Якщо рішення не відкрилося, виконайте команду **.NET: Open Solution** з палітри команд. У вбудованому терміналі виконайте `dotnet restore CL.Crossplatform.sln` і `dotnet build CL.Crossplatform.sln -c Debug`. [Робота з рішеннями .NET](https://code.visualstudio.com/docs/csharp/project-management)
3. **Запуск і налагодження.** У **Solution Explorer** натисніть правою кнопкою на `CL.Avalonia` й виберіть **Debug → Start without Debugging** для звичайного запуску або **Debug → Start New Instance** для налагодження. Також можна відкрити `CL.Avalonia/Program.cs`, натиснути `F5` і вибрати `CL.Avalonia`, якщо редактор запропонує кілька проєктів. Для точок зупину ввімкніть [символи налагодження](#символи-налагодження-для-точок-зупину). [Налагодження C# у Visual Studio Code](https://code.visualstudio.com/docs/csharp/debugging)
4. **Тести.** Відкрийте **Testing** на бічній панелі. Натисніть **Refresh Tests**, якщо список порожній, а потім **Run All Tests** або кнопку запуску біля потрібного тесту. [Тестування через C# Dev Kit](https://code.visualstudio.com/docs/csharp/testing)
5. **Форматування.** У зміненому C#-файлі виконайте **Format Document** з палітри команд. Стандартні клавіші — `Shift+Alt+F` у Windows, `Shift+Option+F` у macOS і `Ctrl+Shift+I` у Linux. [Форматування у Visual Studio Code](https://code.visualstudio.com/docs/editing/codebasics#_formatting)

Розробник проєкту використовує **Visual Studio (варіант 1)**.
