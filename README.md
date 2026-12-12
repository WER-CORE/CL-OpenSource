# Clegendary Launcher

Український лаунчер з відкритим кодом для Minecraft: Java Edition. Працює на Windows, Linux і macOS.

<div align="center">

[![Release](https://img.shields.io/github/v/release/WER-CORE/CL-Win-Edition--Update?label=Release)](https://github.com/WER-CORE/CL-Win-Edition--Update/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/WER-CORE/CL-Win-Edition--Update/total?label=Downloads)](https://github.com/WER-CORE/CL-Win-Edition--Update/releases)
[![GitHub Stars](https://img.shields.io/github/stars/WER-CORE/CL-OpenSource?label=Stars)](https://github.com/WER-CORE/CL-OpenSource/stargazers)
![Platforms](https://img.shields.io/badge/Platforms-Windows%20%7C%20Linux%20%7C%20macOS-555)
![Made in Ukraine](https://img.shields.io/badge/Made%20in-Ukraine-0057b7)

</div>

[Завантажити](https://github.com/WER-CORE/CL-Win-Edition--Update/releases/latest) · [Сайт](https://cl-launcher.app/) · [Вікі](https://wiki.cl-launcher.app/) · [Discord](https://discord.gg/RhyZjACs2U)

Ми розвиваємо український програмний продукт і хочемо, щоб у гравців була якісна альтернатива закритим та небажаним лаунчерам.

> **Свій до свого по своє.** 🇺🇦

## Можливості

- Запуск релізів і снапшотів Minecraft. [BetaCraft](https://betacraft.uk/) додає до списку ранні версії Pre-Classic, Classic, Indev, Infdev, Alpha та Beta.
- Встановлення Fabric, Forge, Quilt, NeoForge, OptiFine та LiteLoader.
- Пошук і встановлення модів, шейдерів, ресурс-паків та мап із Modrinth і CurseForge.
- Встановлення модпаків із Modrinth і CurseForge, створення власних збірок, імпорт `.zip` і `.mrpack`, експорт у `.zip`.
- Вхід через Microsoft і LittleSkin, створення офлайн-профілів і перемикання між акаунтами.
- Каталог серверів і гра з друзями за кодом кімнати. Відкрийте світ для LAN у Minecraft і створіть кімнату в лаунчері.
- Ручне й автоматичне резервне копіювання світів, відновлення з копії в лаунчері.
- Галерея ігрових скриншотів, журнал гри та аналіз збоїв через Agent C.L.
- Налаштування пам’яті для Minecraft і теми лаунчера.

![Головне вікно Clegendary Launcher](distribution/flatpak/screen.png)

## Завантаження

Готові збірки є на [сторінці релізів](https://github.com/WER-CORE/CL-Win-Edition--Update/releases/latest). .NET входить до складу збірок.

| Платформа | Пакети |
| --- | --- |
| Windows x64 | Інсталятор `.exe`, портативна версія `.zip` |
| Linux x64 | AppImage, Flatpak |
| Linux arm64 | AppImage |
| macOS Apple Silicon та Intel | Інсталятор `.pkg`, портативна версія `.zip` |

### Flatpak для Linux x64

Встановлення з репозиторію Clegendary Launcher.

```bash
flatpak install --user https://wer-core.github.io/CL-OpenSource/cl.flatpakref
```

Запуск і оновлення.

```bash
flatpak run io.github.wer_core.cl-opensource
flatpak update --user io.github.wer_core.cl-opensource
```

Для встановлення з файлу завантажте `CLegendaryLauncher-x64.flatpak` зі сторінки релізів і виконайте команду в теці з пакетом.

```bash
flatpak install --user ./CLegendaryLauncher-x64.flatpak
```

## Збірка з вихідного коду

Потрібні Git і .NET SDK 10. Інтерфейс `CL.Avalonia` написаний на C# з Avalonia UI та збирається під .NET 10. Спільне ядро `CL.Core` збирається під .NET 8 і .NET 10 та запускає Minecraft через CmlLib.Core.

```bash
git clone https://github.com/WER-CORE/CL-OpenSource.git
cd CL-OpenSource
dotnet build CL.Crossplatform.sln -c Release
dotnet run --project CL.Avalonia -c Release
```

Для запуску тестів під .NET 8 встановіть також .NET 8 Runtime.

```bash
dotnet test CL.Crossplatform.sln -c Release
```

Команди для вимірювання продуктивності виводить `dotnet run --project CL.Benchmarks -- --help`.

## Як долучитися

- [Повідомити про помилку або запропонувати зміну](https://github.com/WER-CORE/CL-OpenSource/issues). У звіті про помилку вкажіть версію лаунчера, ОС і кроки відтворення.
- [Долучитися до перекладу на Crowdin](https://uk.crowdin.com/project/clegendary-launcher).
- [Запропонувати зміни в коді](CONTRIBUTING.md).

![Графік активності розробки Clegendary Launcher](https://repobeats.axiom.co/api/embed/eb135a870c7422a436699f200c0a2d07feaf6f70.svg "Repobeats analytics image")

## Ліцензія

Код поширюється за [GNU GPL v3 з додатковими умовами](LICENSE). Див. також [політику конфіденційності](PRIVACY.md) і [подяки авторам сторонніх бібліотек та ресурсів](CREDITS.md).

Clegendary Launcher є незалежним проєктом. Торговельна марка Minecraft належить Mojang Synergies AB.

---

<div align="center">

**Підтримайте розвиток українського open-source — залиште ⭐ репозиторію, якщо проєкт вам корисний.**

</div>
