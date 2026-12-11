# Repository Guidelines

## Project Structure & Module Organization

CL Launcher is a cross-platform Minecraft launcher. Use `CL.Crossplatform.sln` as the solution entry point.

- `CL.Core/` contains shared launcher logic, models, services, and platform helpers.
- `CL.Avalonia/` contains the desktop UI. Put AXAML views in `Views/`, their view models in `ViewModels/`, and shared styles and media in `Themes/`, `Assets/`, `Fonts/`, and `Icon/`.
- `CL.Benchmarks/` contains the launcher performance CLI. Its tests live in `CL.Benchmarks.Tests/`, and shared launcher tests live in `CL.Core.Tests/`.
- `distribution/flatpak/` contains Flatpak packaging files.

## Build, Test & Development

Use the .NET 10 SDK. Install the .NET 8 runtime to test the .NET 8 target with its matching runtime, as CI does. Use a compatible Java runtime when testing Minecraft launches.

- `dotnet build CL.Crossplatform.sln -c Release` restores dependencies and builds all projects.
- `dotnet test CL.Crossplatform.sln -c Release` runs both test projects.
- `dotnet run --project CL.Avalonia` starts the desktop launcher.
- `dotnet run --project CL.Benchmarks -- --help` lists benchmark commands.

## Coding Style & Naming

Match neighboring code. Use four-space indentation in C#, PascalCase for types and methods, and camelCase for locals and parameters. Choose descriptive English names and format edited code. See [DEVELOPMENT.md](DEVELOPMENT.md) for local setup and formatting commands.

## Testing Guidelines

Both test projects use xUnit. Name classes `<Subject>Tests` and describe the behavior in test names, for example `RestoreWorldBackupAsync_WhenMovingCurrentWorldFails_PreservesExistingFiles`. Keep regression tests portable across Linux, macOS, and Windows. Core tests target .NET 8 and .NET 10, and benchmark tests target .NET 10. CI checks test results on all three platforms.

## Commits & Pull Requests

Create a focused branch on your fork, such as `fix/world-backup`. Write descriptive commit subjects. Recent history commonly uses prefixes such as `fix:`, `feat:`, and `test:`. In the PR, summarize the change and how you verified it, link related issues when available, and include screenshots for visible UI changes.

Keep private API keys out of commits. Use `secrets.example.json` as a reference for configuration keys.
