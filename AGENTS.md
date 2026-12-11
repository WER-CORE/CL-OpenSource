# Repository Guidelines

## Project Structure & Module Organization

Use `CL.Crossplatform.sln` as the entry point for Clegendary Launcher, a cross-platform Minecraft launcher.

- `CL.Core/` contains shared launcher logic, models, services, and platform helpers.
- `CL.Avalonia/` contains the desktop UI. Put AXAML views in `Views/`, view models in `ViewModels/`, themes in `Themes/`, and media in `Assets/`, `Fonts/`, or `Icon/` as appropriate.
- Gamepad UI navigation lives in `CL.Avalonia/Input/Gamepad/`. Desktop emulation and file-browser logic live in `CL.Core/Input/`.
- `CL.Core.Tests/` covers launcher logic. `CL.Benchmarks/` is the performance CLI, with tests in `CL.Benchmarks.Tests/`. Flatpak packaging lives in `distribution/flatpak/`.

## Build, Test, and Development Commands

Install the .NET 10 SDK and the .NET 8 runtime for the full test matrix. Use a compatible Java runtime when manually testing Minecraft launches.

- `dotnet restore CL.Crossplatform.sln` restores NuGet dependencies.
- `dotnet build CL.Crossplatform.sln -c Release` builds the solution.
- `dotnet run --project CL.Avalonia -c Debug` starts the desktop launcher.
- `dotnet test CL.Crossplatform.sln -c Release` runs both test projects.
- `dotnet run --project CL.Benchmarks -- --help` lists benchmark commands.

## Coding Style & Naming Conventions

Match neighboring code. Default to four spaces in C#, PascalCase for types and methods, and camelCase for locals and parameters. Use descriptive English names. Format changed files with your IDE before committing. See [DEVELOPMENT.md](DEVELOPMENT.md) for IDE setup and formatter shortcuts.

## Testing Guidelines

Both test projects use xUnit. Use `<Subject>Tests` for class names and describe the scenario and expected result, as in `StableChannel_IgnoresPrereleases`. Keep regression tests portable across Windows, Linux, and macOS. CI checks passing tests on all three platforms. Core tests target .NET 8 and .NET 10. Benchmark tests target .NET 10.

## Commits & Pull Requests

Use a focused branch on your fork, such as `fix/gamepad-focus`. Recent commit subjects commonly use descriptive prefixes such as `fix:`, `feat(gamepad):`, and `docs:`. In the PR, summarize the change and verification, link related issues when available, and include screenshots for visible UI changes.

## Local Configuration

Keep private API keys out of commits. Use `secrets.example.json` as a reference for local configuration.
