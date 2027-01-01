# Amba Secret Manager

## Project Overview
.NET 11 CLI tool to manage local secrets (.env files and .secrets directories) across projects. Saves/loads secret files to a centralized user folder using named profiles.

## Terminology
- **Secret files** — .env files and all files inside .secrets directories
- **Profile** — a named set of secret files and folders

## Tech Stack
- C# / .NET 11
- Spectre.Console (CLI framework)
- xUnit (testing)

## Project Structure
```
Amba.SecretManager.slnx
src/Amba.SecretManager/
├── Program.cs
├── Commands/
└── SecretStorage/
tests/Amba.SecretManager.Tests/
scripts/verify.sh
```

## Commands
```bash
# Build
dotnet build Amba.SecretManager.slnx

# Run tests
dotnet test Amba.SecretManager.slnx

# Run the tool
dotnet run --project src/Amba.SecretManager
```

## Guidelines
- Use latest .NET version
- Follow existing code patterns with Spectre.Console.Cli for commands
- Always verify changes build: `dotnet build Amba.SecretManager.slnx`
- Follow instructions in AGENTS.md
