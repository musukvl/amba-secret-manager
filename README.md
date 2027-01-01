# Amba Secret Manager

A .NET CLI tool to manage local secrets across projects. Save `.env` files and `.secrets/` directories in named profiles, then restore them after a clean clone. Choose a directory or an encrypted SQLCipher database for storage.

## Installation

Version 2 requires .NET 11. The CLI command changed from `sm` to `amba-sm`.
Update scripts and aliases. The package ID remains `Amba.SecretManager`.
Back up old profiles before upgrading. Rename profile directories such as
`demo:dev` to a supported name such as `demo-dev` before loading them.

### From source

On Linux x64 the install script builds the bundled SQLCipher libraries on the
first run. On other hosts, download the native build first as described in
[Building from source](#building-from-source).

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

Shows all profiles in the selected store.

```bash
amba-sm list
```

### Inspect a profile

`amba-sm show [profile-name]` shows the saved file tree, file count and total
size in bytes. It defaults to the current directory name. Both providers use
the same output format. The command leaves local files untouched and never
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

Select the provider with the `SM_PROVIDER` environment variable. All commands
use the selected store. Switching providers leaves existing profiles in place
and does not migrate or encrypt the other store.

| `SM_PROVIDER` | Location under the user's home | Storage |
|---|---|---|
| `directory` (default) | `.secret-profiles/<profile>/` | Plaintext files |
| `sqlcipher` | `.secret-profiles.db` | One encrypted SQLite database for all profiles |

SQLCipher requires a nonempty `SM_PASSWORD`. Supply it through a secret manager
or a hidden prompt. Keep a backup of the password outside the project. Anyone
with access to the environment can read it. For example, in Bash:

```bash
export SM_PROVIDER=sqlcipher
read -rs -p 'Database password: ' SM_PASSWORD
echo
export SM_PASSWORD
amba-sm save production
amba-sm show production
unset SM_PASSWORD SM_PROVIDER
```

In PowerShell 7, use `$env:SM_PROVIDER = 'sqlcipher'` and
`$env:SM_PASSWORD = Read-Host 'Database password' -MaskInput`.
SQLCipher creates the database on the first save. An invalid provider, missing
password or incorrect key causes an error without falling back to plaintext.
Restored project files are always plaintext.

Set `AMBA_SM_HOME` to an existing, absolute directory to use a different home. For example,
`AMBA_SM_HOME=/mnt/private amba-sm save demo` saves to `/mnt/private/.secret-profiles/demo`.
In PowerShell, use `$env:AMBA_SM_HOME = 'D:\Private'` before running `amba-sm`. Use the same
setting for `save`, `load`, `list` and `show`. Changing it leaves existing profiles in place.

- A missing, relative or filesystem-root home causes an error. Keep the project and storage directories separate.
- Use a single folder name for a profile. Paths, control characters, trailing spaces or dots, Windows device names and the internal prefix `.amba-sm-` are rejected. Avoid `/ \ : * ? " < > |` and leading hyphens. Pass the name directly without a `--` separator.
- Use regular directories for the storage root and profiles. The scanner skips unrelated links. Linked secret files, links inside secret directories and links in profile or restore paths stop the operation.
- Use a private, trusted filesystem. On Linux and macOS, storage directories use mode `700` and newly saved files use `600`. Restored files use `600` or `700` if the original had owner execute permission. Windows uses a current-user ACL.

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

- **Save** replaces the profile using a private staging directory or a SQLCipher transaction. A failed copy leaves the previous profile intact. A successful save removes stale files from the profile.
- **Load** checks restore paths before writing, then replaces each file individually. A later I/O error can leave earlier files restored. Local files absent from the profile are left alone.
- Profile name defaults to the current directory name if not provided.

## Building from source

Use the .NET 11 SDK and Bash (Git Bash on Windows) from the repository root.
`dotnet build` and `dotnet test` work without the native build. Tests requiring
SQLCipher skip when its libraries are missing. Run `bash scripts/verify.sh` for
the full suite. Release binaries are written to `src/Amba.SecretManager/bin/Release/net11.0/`.

The single `Amba.SecretManager` tool package includes SQLCipher Community with
statically linked OpenSSL for Windows x64, Linux x64/ARM64 (glibc 2.28+) and
macOS x64/ARM64 (13+). To use SQLCipher with `dotnet run`, prepare the native
libraries before building the CLI.

- On Linux x64, install a C compiler, GNU Make, Perl, curl, tar, gzip and xz.
  Packaging runs `bash scripts/build-sqlcipher.sh` automatically. It downloads
  SQLCipher, OpenSSL and Zig, checks pinned SHA-256 hashes and cross-compiles all
  five libraries. Subsequent runs reuse `artifacts/sqlcipher/` while the script
  and output checksums match.
- On other hosts, extract the `sqlcipher` artifact from a trusted
  [CI run](https://github.com/musukvl/amba-secret-manager/actions/workflows/ci.yml)
  for the same revision into `artifacts/sqlcipher/`. The directory should
  contain `build.sha256`, `licenses/` and `runtimes/`. Alternatively, copy that
  directory from a Linux x64 build.

GitHub Actions builds one package and installs it on each target platform.
The checks exercise save/list/show/load, compare the two providers' output
byte for byte and verify that an incorrect password cannot overwrite a profile.
They require no release credentials.

```bash
# Build, test, pack and verify the installed CLI in an isolated directory
bash scripts/verify.sh

# Run just the tests
dotnet test

# Create artifacts/Amba.SecretManager.2.0.0.nupkg
./scripts/pack.sh 2.0.0

# Test an existing package from artifacts/ without rebuilding it
bash scripts/test-package.sh 2.0.0

# Publish to NuGet.org
# Set NUGET_API_KEY in the environment first
./scripts/publish-nuget.sh 2.0.0
```

## Requirements

- [.NET 11 SDK](https://dotnet.microsoft.com/download) or later

## License

[BSD 2-Clause](LICENSE)

The package includes [SQLCipher Community](https://www.zetetic.net/sqlcipher/license/)
(copyright © 2025 Zetetic LLC) and [OpenSSL](https://openssl-library.org/source/license/).
Third-party licenses are in `tools/net11.0/any/licenses/` inside the NuGet package.
