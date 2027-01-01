# Release Notes

## v2.0.0 — Unreleased

- Requires .NET 11. Replace `sm` with `amba-sm` in commands and scripts.
- Back up old profiles before upgrading. Rename directories with unsupported names, such as `build:dev`, to a single portable name such as `build-dev`. The `.amba-sm-` prefix is reserved.
- Run `amba-sm init` or `amba-sm config storage.provider sqlcipher` to save a default. Linux uses `~/.config/amba-secret-manager/.config`. Other platforms use `~/.amba-secret-manager/.config`. A command's `--provider` overrides `SM_PROVIDER`, which overrides the saved default.
- Profiles now live in `~/.amba-secret-manager/profiles/` or `~/.amba-secret-manager/profiles.db`. Back up and move legacy stores before use as described in the README. Set `AMBA_SM_HOME` to change the home for both configuration and data.
- Save prepares a complete replacement before moving the old profile. Empty saves require `--force`. Unexpected arguments after `--` are rejected.
- The CLI checks for links, restricts permissions on stored and restored files, and preserves owner execute permission on Unix.
- `amba-sm backup [destination]` creates a timestamped backup of every profile in one provider. Add `--include-config` only if you intend to include the saved password.
- `amba-sm convert --from directory --to sqlcipher` copies profiles between providers. Use `--force` to replace matching destination profiles. The source and default provider stay unchanged.
- Always pass a profile name to `save`, `load` and `diff`. The CLI no longer infers a profile from the working directory.
- Replace `list` with `ls` and `show` with `tree`. Both start at the root of the selected store. Pass a profile to inspect just that profile.
- Use `create <profile-name>` for an empty profile or start with `set profile/path.env:KEY`. Use `get` to print the value and `ls profile/path.env` to see key names.
- Preview a save using `amba-sm diff <profile-name>`. The output omits secret values.
- For a new encrypted database, `amba-sm init --provider sqlcipher` generates a password in the private config. Back it up securely. `SM_PASSWORD` overrides the saved value without changing it.
- SQLCipher is available on Linux and macOS (x64 and ARM64) or Windows (x64). The default directory provider keeps plaintext files. Switching providers leaves the other store unchanged.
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
