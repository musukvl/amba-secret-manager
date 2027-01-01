# Amba Secret Manager

A .NET CLI tool to manage local secrets across projects. It saves `.env` files and `.secrets/` directories from your project to a centralized user folder (`~/.secret-profiles/`) using named profiles, so you can quickly switch between secret sets or restore them after a clean clone.

## Installation

Version 2 requires .NET 11. The CLI command changed from `sm` to `amba-sm`.
Update scripts and aliases. The package ID remains `Amba.SecretManager`.
Back up old profiles before upgrading. Rename profile directories such as
`demo:dev` to a supported name such as `demo-dev` before loading them.

### From source

```bash
git clone https://github.com/musukvl/amba-secret-manager.git
cd amba-secret-manager
./scripts/install-local.sh 2.0.0
```

### From NuGet

Once version 2.0.0 is available on NuGet.org, install it with the following command.

```bash
dotnet tool install -g Amba.SecretManager --version 2.0.0
```

## Usage

### Save secrets

Saves all `.env` files and `.secrets/` directories from the current project into a profile.

```bash
# Save using the current directory name as profile name
amba-sm save

# Save with an explicit profile name
amba-sm save production
```

**Example:** running `amba-sm save` inside `~/dev/myapp` saves secrets to `~/.secret-profiles/myapp/`.

If the project contains no secrets, `save` exits with an error and preserves the
existing profile. Use `amba-sm save production --force` only if you intend to
replace the profile with an empty one. The flag never ignores a copy error.

### Load secrets

Restores secret files from a profile back into the current directory.

```bash
# Load using the current directory name as profile name
amba-sm load

# Load a specific profile
amba-sm load production
```

**Example:** running `amba-sm load staging` inside `~/dev/myapp` copies files from `~/.secret-profiles/staging/` into `~/dev/myapp/`, preserving folder structure.

### List profiles

Shows all saved profiles.

```bash
amba-sm list
```

### Inspect a profile

`amba-sm show [profile-name]` shows the saved file tree, file count and total
size in bytes. It defaults to the current directory name. The command leaves local files untouched and never
prints secret values.

```text
$ amba-sm show production
production
├── .env
└── api/
    └── .secrets/
        └── key.bin
2 files · 16 bytes
```

## Profile storage

By default, `amba-sm` uses the current user's home directory from .NET. Profiles live in
`~/.secret-profiles` on Linux and macOS and usually in `%USERPROFILE%\.secret-profiles` on Windows.

Set `SM_HOME` to an existing, absolute directory to use a different home. For example,
`SM_HOME=/mnt/private amba-sm save demo` saves to `/mnt/private/.secret-profiles/demo`.
In PowerShell, use `$env:SM_HOME = 'D:\Private'` before running `amba-sm`. Use the same
setting for `save`, `load` and `list`. Changing it leaves existing profiles in place.

- A missing, relative or filesystem-root home causes an error. Keep the project and storage directories separate.
- Use a single folder name for a profile. Paths, control characters, trailing spaces or dots, Windows device names and the internal prefix `.amba-sm-` are rejected. Avoid `/ \ : * ? " < > |` and leading hyphens. Pass the name directly without a `--` separator.
- Use regular directories for the storage root and profiles. The scanner skips unrelated links. Linked secret files, links inside secret directories and links in profile or restore paths stop the operation.
- Secrets are stored in plaintext. Use a private, trusted filesystem. Saving and loading restrict access to the current user. On Linux and macOS, storage directories use mode `700` and newly saved files use `600`. Restored files use `600` or `700` if the original had owner execute permission. Windows uses a current-user ACL.

## What counts as a secret file?

- All `*.env` files (`.env`, `production.env`, `local.env`, etc.) anywhere in the project tree
- All files and subdirectories inside `.secrets/` directories, recursively

Only files matching these rules are saved. Load restores all files from the selected profile except internal metadata. Use only profiles you trust.

## How it works

```
~/dev/myapp/                          ~/.secret-profiles/myapp/
├── .env               amba-sm save   ├── .env
├── backend/           ----------->   ├── backend/
│   ├── .env                          │   ├── .env
│   ├── .secrets/                     │   └── .secrets/
│   │   ├── api_keys.json             │       ├── api_keys.json
│   │   └── creds.json                │       └── creds.json
│   └── Program.cs                    └── frontend/
├── frontend/          amba-sm load       └── .env
│   ├── .env           <-----------
│   └── index.html
└── README.md
```

- **Save** builds the replacement in a private staging directory. A failed copy leaves the previous profile intact. If moving the replacement into place fails, the previous directory is moved back. A successful save removes stale files from the profile.
- **Load** checks restore paths before writing, then replaces each file individually. A later I/O error can leave earlier files restored. Local files absent from the profile are left alone.
- Profile name defaults to the current directory name if not provided.

## Building from source

Run the following commands from the repository root with the .NET 11 SDK and Bash
(Git Bash on Windows). GitHub Actions runs the same build and tests on Linux,
Windows and macOS for pushes and pull requests. It also installs the local package
and runs a save/list/load check. Tests use temporary directories
and require no credentials. Release binaries are written to
`src/Amba.SecretManager/bin/Release/net11.0/`.

```bash
# Build, test, pack and verify the installed CLI in an isolated directory
bash scripts/verify.sh

# Run just the tests
dotnet test

# Create artifacts/Amba.SecretManager.2.0.0.nupkg
./scripts/pack.sh 2.0.0

# Publish to NuGet.org
# Set NUGET_API_KEY in the environment first
./scripts/publish-nuget.sh 2.0.0
```

## Requirements

- [.NET 11 SDK](https://dotnet.microsoft.com/download) or later

## License

[BSD 2-Clause](LICENSE)
