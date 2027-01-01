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

### Choose a default provider

Run `amba-sm init` to choose between plaintext files (`directory`) and encrypted
SQLite (`sqlcipher`). For scripts, specify the provider explicitly.

```bash
amba-sm init --provider sqlcipher
amba-sm config storage.provider
amba-sm config --list
```

The setting applies to all projects under the same home. To change it later,
run `amba-sm config storage.provider directory` or repeat `init`. Without a
terminal, bare `init` keeps the saved provider or selects `directory` on first use.
For a new SQLCipher database, `init` generates a password and saves it in a
[private configuration file](#profile-storage). Keep a secure backup of this
file. Changing the provider with `config` preserves the password and never
generates one.

### Create a profile and use it in two checkouts

Profiles belong to the selected store. Any checkout can use any profile. Always
pass a profile name to `create`, `save`, `load` and `diff`. The CLI never derives
one from the current folder or remembers the last profile you loaded.

```bash
amba-sm init --provider sqlcipher
amba-sm create logbook-dev
amba-sm set logbook-dev/backend/.env:DB_CONNECTION
amba-sm set logbook-dev/backend/.env:API_TOKEN
amba-sm set logbook-stage/backend/.env:DB_CONNECTION

amba-sm ls
amba-sm tree
amba-sm ls logbook-dev/backend/.env

cd ~/dev/checkout-a
amba-sm load logbook-dev
# Edit backend/.env locally
amba-sm diff logbook-dev
amba-sm save logbook-dev
amba-sm backup

cd ~/dev/checkout-b
amba-sm load logbook-dev
```

`create` makes an empty profile without scanning the current folder. It fails if
the name is taken. You can skip `create` and start with `set`, as in the
`logbook-stage` example. The two profiles stay independent.

### Browse profiles

| Command | Output |
|---|---|
| `amba-sm ls` | All profile names |
| `amba-sm ls logbook-dev` | Immediate files and folders |
| `amba-sm ls logbook-dev/backend` | Children of the stored folder |
| `amba-sm ls logbook-dev/backend/.env` | Key names without values |
| `amba-sm tree` | All profiles with their file trees, counts and sizes |
| `amba-sm tree logbook-dev` | The selected profile's tree and totals |

### Read and edit stored values

The address is `<profile>/<relative-path.env>:<KEY>`. Use forward slashes on
every platform. The profile is mandatory, including for a root file such as
`logbook-dev/.env:API_TOKEN`.

```bash
amba-sm set logbook-dev/backend/.env:API_TOKEN
amba-sm set logbook-dev/backend/.env:API_TOKEN --stdin < /secure/input
amba-sm get logbook-dev/backend/.env:API_TOKEN
```

`get` prints the value in plaintext. A missing key fails, while an empty
value prints a blank line. `set` prompts with hidden input or reads one line
from stdin. A blank line sets an empty value. It creates missing profiles,
folders and env files. A stored edit leaves the local files alone. Run `load`
to apply it. Saving a stale checkout can overwrite your stored edits.

Key editing supports UTF-8 files with one assignment per line, optional
`export`, single and double quotes, blank lines and comments. An unquoted
`#` starts a comment. Names are case-sensitive and start with a letter or
underscore, followed by letters, digits, underscores, dots or hyphens.
For duplicate keys, the last assignment wins and only that assignment is
updated. Values are read without shell evaluation or variable expansion.
Unsupported syntax, including multiline assignments, stops key editing.
`save` and `load` still copy those files byte for byte.

### Preview a save

```text
$ amba-sm diff logbook-dev
Save preview for 'logbook-dev' (stored -> local)
~ backend/.env
  + NEW_KEY
  ~ DB_CONNECTION
  - OLD_KEY
- backend/.secrets/obsolete.pem
+ frontend/local.env
```

`+` marks additions, `~` changes and `-` removals that the next save would
make. For modified env files the preview shows changed key names when it can
parse both versions. Formatting, executable flags, binary files and unsupported
env syntax are compared at file level. The comparison runs in process without
Git or temporary plaintext exports. It does not modify the store or the checkout.

### Save and load files

```bash
amba-sm save logbook-dev
amba-sm load logbook-dev
```

`save` replaces the named profile with the current project's secret files.
An empty scan fails unless you explicitly pass `--force`. Use
`amba-sm save logbook-dev --force` only if you intend to replace the profile
with an empty one. The flag never ignores a copy error.

`load` restores the named profile into the current directory and overwrites
matching files. It leaves local files absent from the profile in place.

### Back up all profiles

```bash
amba-sm backup
amba-sm backup /mnt/private/backups --provider directory
amba-sm backup /mnt/private/backups --provider sqlcipher --include-config
```

Each run creates a new timestamped directory under `~/.amba-secret-manager/backups/`
or the supplied parent. The last line of output is the absolute path to this
backup. It contains all profiles from the selected provider, including empty
profiles. Directory backups contain plaintext files. SQLCipher backups use the
same password as the source database. The command stops if there are no profiles.

**Keep backups outside your projects.** The default backup excludes the config.
Keep the original password separately. Use `--include-config` to copy the existing
config file, including its **plaintext password**, into the backup. This copies
the saved settings even if you selected a different provider for the command.
Environment overrides such as `SM_PASSWORD` are never written to the backup.

Each backup is a separate CLI home. To restore a profile, open a project outside
the backup and set `AMBA_SM_HOME` to the directory printed by `backup`. For
SQLCipher, supply the original `SM_PASSWORD` if the config is absent or if the
database used an override.

```bash
cd ~/dev/myapp
backup=/mnt/private/backups/sqlcipher-20270101-120000-0000000Z
AMBA_SM_HOME="$backup" amba-sm ls --provider sqlcipher
AMBA_SM_HOME="$backup" amba-sm load production --provider sqlcipher
```

### Convert between providers

```bash
amba-sm convert --from directory --to sqlcipher
amba-sm ls --provider sqlcipher
amba-sm config storage.provider sqlcipher
```

`convert` copies all profiles and leaves the source and default provider unchanged.
The last command above explicitly changes the default after verification.
Omit `--from` to use the selected provider. `--provider` is an alias for `--from`.
The destination must be different and must be specified with `--to`. To copy
back into **plaintext files**, use `amba-sm convert --from sqlcipher --to directory`.

If any name already exists, the command stops before replacing profiles.
`--force` replaces only matching profiles and keeps unrelated ones. SQLCipher
imports use one transaction. Directory imports stage every profile first, then
replace profiles individually. A filesystem error during the final moves can
leave some profiles updated. Avoid concurrent changes to directory profiles
during backup or conversion.

When converting to a new SQLCipher database without a saved password or
`SM_PASSWORD`, the CLI generates a password in the private config just as
`init` does. Back up that file securely. Existing databases require their
original password.

## Profile storage

For profile commands, backups and the source of a conversion, the first applicable choice wins.

1. The command option, for example `amba-sm ls --provider directory`.
2. The `SM_PROVIDER` environment variable.
3. The default saved in the configuration file.
4. The built-in default, `directory`.

`amba-sm config storage.provider` shows the default without temporary overrides.
`config` and `config --list` omit the password. On Linux, settings live in
`~/.config/amba-secret-manager/.config`. If that file is missing, the CLI reads
the previous `~/.amba-secret-manager/.config` and uses the new path on the next
configuration write. macOS and Windows keep `~/.amba-secret-manager/.config`.

| Provider | Location | Storage |
|---|---|---|
| `directory` | `~/.amba-secret-manager/profiles/<profile>/` | Plaintext files |
| `sqlcipher` | `~/.amba-secret-manager/profiles.db` | One encrypted SQLite database for all profiles |

Switching providers leaves both stores unchanged. To upgrade from the previous
layout, close running instances and back up your data. Run `amba-sm init` to
create the private directory. Move `~/.secret-profiles/` to
`~/.amba-secret-manager/profiles/` and `~/.secret-profiles.db` to
`~/.amba-secret-manager/profiles.db` if present. Keep any SQLite journal, WAL
and SHM files with their database under the matching new names. Never overwrite
an existing destination. If only a legacy store exists for the selected provider,
the CLI reports both paths and stops.

### SQLCipher passwords

For a new database, leave `SM_PASSWORD` unset to use the generated password.

```bash
amba-sm init --provider sqlcipher
amba-sm save production
amba-sm tree production
amba-sm load production
```

`init` stores 32 random bytes encoded as Base64 in the `password` field of
the `[sqlcipher]` section. The config contains the password in plaintext.
On Unix, the app's config directory has mode `700` and the file has mode
`600`. On Windows, access is restricted to the current user. Keep a secure
backup separate from the database. Losing the only copy of the password
means losing access to the profiles.

SQLCipher creates the database on the first write, including `create`, `set` or `save`. `SM_PASSWORD` overrides the
stored password for every invocation where it is set. Its value is never
copied into the config. If you set it for the first write, keep that password
and supply it again to access the database. A wrong password stops the
command without retrying the saved password or switching to plaintext.

Repeating `init` preserves any saved password. If a database exists without a
saved password, restore the original config or supply the original password
through `SM_PASSWORD`. Reinitializing cannot recover or change a database
password. Restored project files are always plaintext.

### Custom home

Set `AMBA_SM_HOME` to an existing, absolute directory to use a different home. For example,
`AMBA_SM_HOME=/mnt/private amba-sm save demo` with the directory provider saves to
`/mnt/private/.amba-secret-manager/profiles/demo`.
In PowerShell, use `$env:AMBA_SM_HOME = 'D:\Private'` before running `amba-sm`. Use the same
setting for configuration and profile commands. Changing it leaves existing profiles in place.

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
~/dev/myapp/                          ~/.amba-secret-manager/profiles/myapp/
├── .env               save myapp     ├── .env
├── backend/           ----------->   ├── backend/
│   ├── .env                          │   ├── .env
│   ├── .secrets/                     │   └── .secrets/
│   │   ├── api_keys.json             │       ├── api_keys.json
│   │   └── creds.json                │       └── creds.json
│   └── Program.cs                    └── frontend/
├── frontend/          load myapp         └── .env
│   ├── .env           <-----------
│   └── index.html
└── README.md
```

- **Save** replaces the profile using a private staging directory or a SQLCipher transaction. A failed copy leaves the previous profile intact. A successful save removes stale files from the profile.
- **Load** checks restore paths before writing, then replaces each file individually. A later I/O error can leave earlier files restored. Local files absent from the profile are left alone.
- Profile names are explicit and independent of checkout names.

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
The checks exercise save/ls/tree/load, compare the two providers' output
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
