# Agents Guidelines

## Project Overview
The project is a dotnet CLI tool to manage secrets.
The main idea is to save secret files like .env into a user catalog.

# Terminology
- **Secret files** — all `*.env` files (e.g. `.env`, `production.env`, `local.env`) and all files/subdirectories inside `.secrets/` directories (recursively)
- **Profile** — a named set of secret files in the selected directory or SQLCipher store.
- **Profile name** — always explicit. Never infer it from the current directory or a previous command.

# Main Functions

## Save profile — `amba-sm save <profile-name> [--force]`
- Scan the current directory recursively for `*.env` files and all files under `.secrets/`, preserving relative paths.
- Stage the entire replacement before moving the old profile. Roll back if the new directory cannot be moved into place. Use a transaction for SQLCipher.
- An empty save requires `--force`. Never follow links when copying secrets.
- Save without prompting. `amba-sm diff <profile-name>` previews changes without printing secret values.

## Load profile — `amba-sm load <profile-name>`
- Restore all files except internal metadata from the named profile into the current directory, preserving folder structure and overwriting matching files.
- If the profile does not exist, exit with error "Profile not found".

## Browse and edit profiles
- `amba-sm ls` lists profiles, excluding internal working directories and links. With a path, list direct children or env key names.
- `amba-sm tree [profile-name]` shows the tree for one or all profiles. Neither command reveals values.
- `amba-sm create <profile-name>` creates an empty profile without overwriting an existing one.
- `amba-sm get <profile/path.env:KEY>` reads a stored value. `set` creates missing profiles, folders, files and keys without touching the checkout.

## General Rules
- Read and understand existing code before making changes
- Keep changes minimal and focused on the task at hand
- Do not add unnecessary abstractions, helpers, or utilities
- Do not add comments, docstrings, or type annotations to code you didn't change

## Code Style
- Follow existing conventions in the codebase
- Use file-scoped namespaces
- Use primary constructors where appropriate
- Prefer pattern matching and modern C# features

## Testing
- Every new feature or bug fix must include corresponding tests
- Run `dotnet test Amba.SecretManager.slnx` before considering work complete
- Tests use xUnit with temporary directory fixtures (see StorageServiceTest.cs for patterns)
- Test classes implement IDisposable for cleanup of temp directories

## Build Verification
- Always run `dotnet build Amba.SecretManager.slnx` after making changes
- Fix all build errors and warnings before submitting

## Git
- Write concise commit messages focused on "why" not "what"
- One logical change per commit
