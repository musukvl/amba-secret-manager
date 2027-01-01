# Release Notes

## v2.0.0 — Unreleased

- Requires .NET 11. Replace `sm` with `amba-sm` in commands and scripts.
- Back up old profiles before upgrading. Rename directories with unsupported names, such as `build:dev`, to a single portable name such as `build-dev`. The `.amba-sm-` prefix is reserved.
- Use `AMBA_SM_HOME` to select an existing absolute home directory for either provider. The directory provider uses `.secret-profiles/` and SQLCipher uses `.secret-profiles.db`.
- Save prepares a complete replacement before moving the old profile. Empty saves require `--force`. Unexpected arguments after `--` are rejected.
- The CLI checks for links, restricts permissions on stored and restored files, and preserves owner execute permission on Unix.
- Use `amba-sm show [profile-name]` to inspect saved paths and sizes without printing values or restoring files.
- Set `SM_PROVIDER=sqlcipher` and supply `SM_PASSWORD` to store profiles in an encrypted database on Linux and macOS (x64 and ARM64) or Windows (x64). The default directory provider keeps plaintext files. Switching providers leaves the other store unchanged.
- CI installs the same package on all five targets and tests the native libraries and CLI commands.

## v1.0.1 — 2026-03-21

Initial public release of Amba Secret Manager as a .NET global tool.

### Features
- **`sm save [profile-name]`** — save `.env` files and `.secrets/` directories from the current project into a named profile at `~/.secret-profiles/`
- **`sm load [profile-name]`** — restore secret files from a profile back into the current directory
- **`sm list`** — list all saved profiles
- Profile name defaults to the current directory name when not specified
- Save performs a clean replace — the entire profile is deleted and recreated each time
- `.secrets/` directories are copied recursively, preserving nested subdirectories

### Installation
```bash
dotnet tool install -g Amba.SecretManager
```
