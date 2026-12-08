# DiskScout

[![CI](https://github.com/vlytvynchyk/disk-scout/actions/workflows/ci.yml/badge.svg)](https://github.com/vlytvynchyk/disk-scout/actions/workflows/ci.yml)
[![NuGet](https://img.shields.io/nuget/v/DiskScout?logo=nuget&color=blue)](https://www.nuget.org/packages/DiskScout)
[![NuGet Downloads](https://img.shields.io/nuget/dt/DiskScout?logo=nuget&color=green)](https://www.nuget.org/packages/DiskScout)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](https://opensource.org/licenses/MIT)

Fast disk usage analyzer with visual breakdown, space waster detection, and cleanup suggestions.

![diskscout screenshot](https://raw.githubusercontent.com/vlytvynchyk/disk-scout/main/docs/disk-usage.png)

## Features

- Parallel directory scanning for fast analysis
- Color-coded visual bar charts in the terminal
- Interactive drill-down navigation, or several folder levels at once (`--levels`)
- Finds build output and caches untouched for months (`--older-than`)
- Measures a cleanup: compares a scan with a saved report, down to the drive's free space (`--compare`)
- Finds duplicate clones of the same repository, and package caches wherever their environment variables moved them
- Shows how to move caches, WSL and Docker to another drive instead of deleting them (`--move-to`)
- An MCP server for AI agents (`diskscout mcp`): scan once, then look around, explain and rescan from memory
- JSON on stdout for scripts and AI agents (`--format json`), with a versioned schema
- Identifies common space wasters: `node_modules`, `bin/obj`, `.git`, package-manager caches (npm, pnpm, Yarn, pip, uv, NuGet, Gradle, Maven, Go, Cargo), browser caches, temp files, Docker and WSL disks, Python venvs, and more
- Spots reclaimable Windows system files: `hiberfil.sys`, `Windows.old`, crash dumps
- Says what a scan couldn't see: folders it couldn't read (run as Administrator to include them) and, for a whole drive, how much of the used space isn't in the scan
- Leaves cloud-only placeholders (OneDrive "online-only" files) out of the totals and reports their size apart; on ReFS (Dev Drive) it notes that block-cloned copies share disk space
- Suggests cleanup commands for each category
- File type distribution analysis
- Top N largest files listing

## Install

### As a .NET tool (recommended)

```bash
dotnet tool install -g DiskScout
```

Requires the .NET 10 runtime or newer.

### As a standalone executable

Download the latest release from [GitHub Releases](https://github.com/vlytvynchyk/disk-scout/releases). These need nothing else installed.

## Usage

```bash
# Scan current drive (interactive)
diskscout

# Scan a specific path
diskscout --path C:\Users

# Non-interactive with custom settings
diskscout --path C:\ --no-interactive --min-size 50MB --top-files 30

# Disable cleanup suggestions
diskscout --no-suggest

# Skip node_modules and .git for faster scans
diskscout --path C:\projects --exclude node_modules,.git

# Export results to JSON or CSV
diskscout --path C:\ --no-interactive --output report.json
diskscout --path C:\ --no-interactive --output report.csv

# Show three folder levels at once instead of drilling down
diskscout --path C:\Users --levels 3 --no-interactive

# Only build output, caches and dependencies untouched for 3 months
diskscout --path D:\repos --older-than 3m --no-interactive

# Every NuGet and npm cache location, not only the five largest
diskscout --category nuget-packages,npm-cache --wasters-limit all --no-interactive

# Measure a cleanup: save a report, clean up, then compare (scans the same folder again)
diskscout --path D:\ --no-interactive --output before.json
diskscout --compare before.json --no-interactive

# Also show how to move caches, WSL and Docker to another drive (prints the steps; moves nothing)
diskscout --path C:\ --move-to D:\packages --no-interactive

# Run as an MCP server for AI agents (see "MCP server" below)
diskscout mcp

# Print JSON instead of the text report (for scripts and AI agents)
diskscout --path C:\ --format json
```

## Example Output

```
$ diskscout --path D:\Projects

  Scanning D:\Projects ...
  Scanned 84,310 directories.

  Disk Usage Analysis: D:\Projects
  Total: 187.45 GB  |  512,083 files  |  84,310 directories
  Drive D:\  [█████████████████████████░░░░░░░░░░░░░░░]  63.8% used  (175.20 GB free of 484.00 GB)
────────────────────────────────────────────────────────────────────────────────────────────────────

  Largest directories and files:

  [ 1]  ████████████████████████    68.32 GB   36.4%  backend/
  [ 2]  ██████████░░░░░░░░░░░░░░    41.75 GB   22.3%  ml-training/
  [ 3]  █████░░░░░░░░░░░░░░░░░░░    25.10 GB   13.4%  mobile-app/
  [ 4]  ████░░░░░░░░░░░░░░░░░░░░    18.93 GB   10.1%  frontend/
  [ 5]  ███░░░░░░░░░░░░░░░░░░░░░    14.67 GB    7.8%  data-pipeline/
  [ 6]  ██░░░░░░░░░░░░░░░░░░░░░░    10.24 GB    5.5%  infrastructure/
  [ 7]  █░░░░░░░░░░░░░░░░░░░░░░░     8.44 GB    4.5%  archived/

  File types by size:

    .bin               ████████████████████    38.21 GB
    .dll               ██████░░░░░░░░░░░░░░    14.82 GB
    .js                ████░░░░░░░░░░░░░░░░    11.53 GB
    .pth               ████░░░░░░░░░░░░░░░░     9.67 GB
    .exe               ███░░░░░░░░░░░░░░░░░     7.34 GB
    .node              ██░░░░░░░░░░░░░░░░░░     5.18 GB
    .jar               ██░░░░░░░░░░░░░░░░░░     4.90 GB
    .nupkg             █░░░░░░░░░░░░░░░░░░░     3.42 GB
    .so                █░░░░░░░░░░░░░░░░░░░     2.85 GB
    .whl               █░░░░░░░░░░░░░░░░░░░     2.31 GB
    (other)            ░░░░░░░░░░░░░░░░░░░░    87.22 GB
```

### Interactive drill-down

```
  Enter number to drill into a directory, b to go back, q to quit: 4

  Disk Usage Analysis: D:\Projects\frontend
  Total: 18.93 GB  |  185,420 files  |  12,830 directories
  Drive D:\  [█████████████████████████░░░░░░░░░░░░░░░]  63.8% used  (175.20 GB free of 484.00 GB)
────────────────────────────────────────────────────────────────────────────────────────────────────

  Largest directories and files:

  [ 1]  ████████████████████████     7.82 GB   41.3%  web-dashboard/
  [ 2]  ████████████░░░░░░░░░░░░     5.14 GB   27.2%  design-system/
  [ 3]  █████░░░░░░░░░░░░░░░░░░░     3.21 GB   17.0%  marketing-site/
  [ 4]  ██░░░░░░░░░░░░░░░░░░░░░░     1.68 GB    8.9%  admin-panel/
  [ 5]  █░░░░░░░░░░░░░░░░░░░░░░░     1.08 GB    5.7%  shared-components/

  Enter number to drill into a directory, b to go back, q to quit:
```

### Cleanup suggestions

```
  Cleanup suggestions:

    Safe to reclaim: 24.46 GB  |  Needs review: 8.74 GB  |  Shown for context: 287.3 MB

    1. Delete node_modules folders and reinstall when needed
       Potential savings: 12.38 GB
       Command: Run in PowerShell: npx npkill  (interactive node_modules cleaner)

    2. (needs review) Remove virtual environments no project uses any more (a project rebuilds one from its requirements)
       Potential savings: 8.74 GB
       Command: Run in PowerShell: Remove-Item -Recurse -Force <venv folder>

    3. Delete bin/ and obj/ of projects you aren't working on (dotnet clean leaves most of them); the next build recreates them
       Potential savings: 5.62 GB
       Command: Run in PowerShell (inside project): Remove-Item -Recurse -Force bin, obj
         To list only the projects nobody built for 3 months: diskscout --category dotnet-build-output --older-than 3m --wasters-limit all

    4. Clean Rust build artifacts
       Potential savings: 3.91 GB
       Command: Run in PowerShell (inside project): cargo clean

    5. Clear browser caches from browser settings
       Potential savings: 2.15 GB
       Command: Open your browser > Settings > Privacy > Clear browsing data

    6. Delete __pycache__ directories
       Potential savings: 412.7 MB
       Command: Run in PowerShell: Get-ChildItem -Recurse -Directory -Filter __pycache__ | Remove-Item -Recurse

    7. (for context) Run git gc in each repo, use shallow clones, or Git LFS for large files
       Size: 287.3 MB
       Command: Run in PowerShell (inside repo): git gc --aggressive --prune=now
```

### System drive

Scanning a whole drive also turns up package-manager caches, Docker and WSL disks, and Windows' own files:

```
$ diskscout --path C:\

  Cleanup suggestions:

    Safe to reclaim: 70.80 GB  |  Needs review: 25.60 GB  |  Shown for context: 128.93 GB

    1. (for context) Remove unused Docker data, then let Docker Desktop compact its virtual disk (pruning alone does not shrink docker_data.vhdx)
       Size: 128.93 GB
       Command: Run in PowerShell: docker system df   (what is unused)
         docker system prune -a
         Then quit Docker Desktop: since 4.34 it compacts docker_data.vhdx when it quits, if it can return 16 GB or more. Scan again to check.
         If the disk didn't shrink, keep Docker Desktop closed and, in PowerShell as Administrator:
         wsl --shutdown
         diskpart
           select vdisk file="C:\Users\you\AppData\Local\Docker\wsl\disk\docker_data.vhdx"
           attach vdisk readonly
           compact vdisk
           detach vdisk

    2. Clear the NuGet global packages folder (the next restore downloads what it needs; packages from feeds you can no longer reach can't come back)
       Potential savings: 45.50 GB
       Command: Run in PowerShell: dotnet nuget locals global-packages --clear

    3. (needs review) Turn off hibernation if you don't use it (this also turns off Fast Startup)
       Potential savings: 25.60 GB
       Command: Run in PowerShell as Administrator: powercfg /h off
         To keep Fast Startup with a smaller file instead: powercfg /h /type reduced

    4. Clear the pip cache
       Potential savings: 13.34 GB
       Command: Run in PowerShell: pip cache purge

    5. Clear the npm cache
       Potential savings: 11.96 GB
       Command: Run in PowerShell: npm cache clean --force
```

## Options

| Option | Short | Default | Description |
|---|---|---|---|
| `--path` | `-p` | Current drive | Path to scan |
| `--depth` | `-d` | 50 | Folder levels kept in the tree. Deeper folders are still read and counted in the totals, but not listed (like `du -d`). To skip folders, use `--exclude` |
| `--min-size` | `-m` | 1MB | Minimum size to display (e.g., 500KB, 10MB, 1GB) |
| `--top-files` | `-t` | 20 | Number of largest files to show |
| `--no-suggest` | | false | Hide space wasters and cleanup suggestions |
| `--exclude` | `-e` | | Comma-separated directory names to skip |
| `--output` | `-o` | | Export results to file (.json or .csv) |
| `--levels` | `-l` | 1 (text), 3 (JSON) | Folder levels shown in the tree. Level 1 lists up to 25 rows; each deeper level lists up to 10 rows under its folder, indented |
| `--older-than` | | | Report only space wasters with no write in this long: `90d`, `12w`, `6m`, `1y`. A location counts as written when any file or folder in it was written, created or renamed |
| `--category` | `-c` | | Report only these space wasters: comma-separated ids or category names from [Space Wasters Detected](#space-wasters-detected) |
| `--wasters-limit` | `-w` | 5 | Locations listed per space-waster category in the text report: a number, or `all`. The JSON report always lists all |
| `--compare` | | | Compare with a JSON report saved earlier: the change in the drive's free space and in the scanned total, the biggest changes as a tree, and the change per space-waster category. Without `--path`, scans the folder the report is of. The report must have `schemaVersion` 2: reports from versions without `--compare` can't be used |
| `--format` | `-f` | text | What goes to stdout: `text`, or `json`. With `json`, stdout holds one JSON document and nothing else, there's no drill-down, and notes go to stderr |
| `--move-to` | | | A folder, e.g. on another drive. Each suggestion whose locations can be moved gets the steps too, as "Or move it:": caches through their environment variables (NuGet is moved, the others are cleared and download again), WSL distros with `wsl --manage --move`, and Docker Desktop's disk in its settings. Locations already under the folder are left out. Nothing is moved: it's text, like the commands |
| `--no-interactive` | | false | Disable interactive drill-down. It is also skipped when the input or output is redirected |
| `--no-color` | | false | Disable color output. Color is also off when `NO_COLOR` is set or the output is redirected to a file or pipe |

### Exit codes

| Code | Meaning |
|---|---|
| 0 | The scan ran. A scan stopped with Ctrl+C also exits 0, after showing partial results. |
| 1 | Run-time error, such as a path that doesn't exist |
| 2 | Wrong command line: an unknown option, or a value DiskScout can't use (`--min-size 10XB`, a negative `--depth`) |

## For scripts and AI agents

```bash
diskscout --path <folder> --format json
```

- **stdout holds one JSON document and nothing else.** Progress, notes and errors go to stderr. There's no prompt and no colour. Without `--path`, on a system with no current drive, every fixed drive is scanned and stdout holds a JSON array of reports.
- **Check the exit code** first (see [Exit codes](#exit-codes)). On 1 or 2, stdout is empty and stderr says why.
- **A whole drive takes a minute or more.** Scan the folder you care about when you can. Use `--exclude` to skip folders; `--depth` and `--levels` only limit how much of the tree is listed, not what is read.
- **DiskScout never deletes anything.** `suggestions[].command` is text for a person to read and run; `requiresAdmin` says when it needs an elevated shell.
- **To check what a cleanup freed,** save `--output before.json` first. Afterwards run `diskscout --compare before.json --format json` and read `comparison.drive.freeChange`: the drive's free space is what counts, since the scanned totals are logical sizes.

### JSON report (schema version 2)

Sizes are in bytes and times in ISO 8601. A field with no value is left out.

| Field | What it holds |
|---|---|
| `schemaVersion` | `2`. Version 2 only adds fields to version 1, the report of earlier versions, which has no `schemaVersion` |
| `tool` | `name`, `version` |
| `scan` | `path`, `startedAt`, `durationMs`, `complete` (false after Ctrl+C: the numbers are partial), `elevated`, `depth`, `excluded`, `directoriesScanned`, and the filters `notWrittenSince` (`--older-than`) and `categories` (`--category`) when given, and `moveTo` (`--move-to`) |
| `drive` | `name`, `format` (NTFS, ReFS, ...), `totalBytes`, `freeBytes`, `usedBytes` |
| `coverage` | `scannedBytes`; for a whole drive, `usedBytes` and `unaccountedBytes` (used space the scan didn't count); `cloudOnlyBytes` (online-only files, in no total); `sharesBlocks` (ReFS: block-cloned copies share space); `unreadableCount` and `unreadable` (folders that couldn't be read, so their contents are in no total) |
| `path`, `totalSize`, `fileCount`, `directoryCount` | The scanned folder's totals |
| `tree` | The folder, `--levels` deep (default 3): `name`, `path`, `size`, `newestWrite`, `files`, `dirs`, `children`, and `file`, `denied`, `link`, `truncated` when true. Children under `--min-size` are added up in `otherSize` and `otherCount` |
| `topDirectories` | The 50 largest subfolders: `path`, `size` |
| `largestFiles` | The largest files of 100 MB or more (`--top-files`): `path`, `size` |
| `fileTypes` | The 30 largest file types: `extension`, `size` |
| `spaceWasters` | Every location found: `category`, `ruleId`, `kind`, `path`, `size`, `newestWrite`, `description` |
| `suggestions` | One per category of 50 MB or more: `category`, `ruleId`, `kind`, `action`, `potentialSavings`, `command`, `requiresAdmin`, and with `--move-to`, `relocate`: the steps to move the locations instead, when the rule has them |
| `comparison` | With `--compare`: `beforeStartedAt`, `drive` (`freeBefore`, `freeAfter`, `freeChange`), `totalBefore`, `totalAfter`, `totalChange`, `changes` (`path`, `before`, `after`, `change`, `status`: `changed`, `deleted` or `new`), `categories` (`category`, `ruleId`, `before`, `after`, `change`, `locationsBefore`, `locationsAfter`) |

`kind` says what deleting a location means: `reclaimable` (it downloads or rebuilds on demand), `review` (it frees space but loses something: decide case by case) or `info` (shown for context: deleting it is not how to get the space back). Add up sizes per kind only. [Space Wasters Detected](#space-wasters-detected) gives each rule's kind.

### MCP server

`diskscout mcp` runs DiskScout as an [MCP](https://modelcontextprotocol.io/) server on stdin and stdout. An agent scans once; the scan stays in memory, so looking around, explaining and checking a cleanup need no new scan. To add it to Claude Code:

```bash
claude mcp add diskscout -- diskscout mcp
```

Other clients take the same command in their configuration:

```json
{ "mcpServers": { "diskscout": { "command": "diskscout", "args": ["mcp"] } } }
```

| Tool | What it does |
|---|---|
| `scan` | Scans a drive or folder (`path`, `depth`, `exclude`) and waits up to 45 seconds. A scan that finishes in time comes back `complete`, with a summary: sizes, space-waster totals per kind and per category, the largest folders and files, the drive and coverage (the 10 shallowest unreadable folders; `unreadableCount` counts them all). A longer one, such as a large system drive, comes back `running` with a `scanId` to pass to `scan_status` |
| `scan_status` | The progress of a scan (folders read so far), or its summary once it is complete |
| `children` | The folders and large files inside a path, from memory (`levels`, `minSize`) |
| `wasters` | Space wasters, largest first, with each category's cleanup suggestion. Filters: `category`, `kind`, `olderThan`, `limit` |
| `explain` | Why a path is or isn't reported: the rule that claims it, the reported folder it is inside, or the space wasters inside it |
| `rescan` | Scans one folder again after a cleanup, updates the scan in memory, and returns the folder's size before and after and the change in the drive's free space |
| `relocation_plan` | The `--move-to` steps as data: what can move to a `target` folder, and how |

- **Every tool only reads.** They are marked read-only and not destructive, and the commands in their results are text for the user to review and run.
- Results use the JSON report's field names: a space waster or a suggestion looks the same as in `--format json`.
- Tools that read a scan take an optional `scanId`. Without it, tools given a path use the newest finished scan that holds it, and the others use the newest scan. The server keeps the last three scans.
- Paths are absolute. On Windows either slash works, case doesn't matter, and 8.3 short names (`C:\Users\JOHNDO~1`) are expanded.

## Interactive Mode

After scanning, use the interactive drill-down to explore directories:
- Enter a **number** to drill into that directory
- Press **b** to go back to the parent
- Press **q** to quit

## Space Wasters Detected

| Category | Id | Kind | What it finds |
|---|---|---|---|
| node_modules | `node-modules` | reclaimable | Node.js dependency folders |
| .NET Build Output | `dotnet-build-output` | reclaimable | `bin/` and `obj/` next to a `.csproj`, `.fsproj` or `.vbproj` file |
| Git Repositories | `git-repositories` | info | Large `.git` directories (>50MB) |
| Duplicate Clones | `duplicate-clones` | review | Repositories of 50 MB or more with the same `origin` as a more recently changed clone in the scan (the https and SSH forms of a remote count as one). The newest clone isn't listed. The suggestion checks for uncommitted, stashed and unpushed work before deleting |
| Stale Worktree Entries | `stale-worktree-entries` | info | `.git/worktrees` entries whose worktree folder was deleted: they keep their branch checked out. Suggests `git worktree prune -v` |
| NuGet Packages | `nuget-packages` | reclaimable | `~/.nuget/packages`, the global packages folder. Packages from feeds you can no longer reach can't be downloaded again |
| NuGet HTTP Cache | `nuget-http-cache` | reclaimable | The NuGet HTTP cache (`v3-cache`): a second copy of each downloaded package |
| npm Cache, pnpm Store, Yarn Cache | `npm-cache`, `pnpm-store`, `yarn-cache` | reclaimable | JavaScript package caches |
| pip Cache, uv Cache | `pip-cache`, `uv-cache` | reclaimable | Python package caches |
| Gradle Cache, Maven Repository | `gradle-cache`, `maven-repository` | reclaimable | `~/.gradle/caches`, `~/.m2/repository` |
| Go Cache, Cargo Cache | `go-cache`, `cargo-cache` | reclaimable | Go module and build caches, Cargo registry |
| Cypress Cache, Playwright Browsers | `cypress-cache`, `playwright-browsers` | reclaimable | Downloaded test-runner binaries and browsers |
| Android SDK Images | `android-sdk-images` | review | Android emulator system images and the emulator (`Android/Sdk/system-images`, `Android/Sdk/emulator`) |
| Arduino Cores | `arduino-cores` | review | Board cores and toolchains in `Arduino15/packages` |
| nvm Node Versions | `nvm-node-versions` | review | Node.js versions installed with nvm or nvm-windows |
| Azure Functions Core Tools | `azure-functions-core-tools` | review | The Core Tools versions Visual Studio downloads to `AzureFunctionsTools/Releases` |
| Python Cache | `python-cache` | reclaimable | `__pycache__` directories |
| Python Virtual Envs | `python-virtual-envs` | review | Any folder with `pyvenv.cfg` (venv, virtualenv, uv and Poetry write one), whatever its name, and tox's `.tox` |
| Rust Build Output | `rust-build-output` | reclaimable | `target/` next to `Cargo.toml` |
| JavaScript Build Caches | `javascript-build-caches` | reclaimable | `.next/` and `.turbo/` next to `package.json`, and `.nx/cache/` and `.angular/cache/` in a folder with `package.json` |
| Gradle Build Output | `gradle-build-output` | reclaimable | `build/` next to `build.gradle` or `build.gradle.kts` |
| Hugo Generated Resources | `hugo-generated-resources` | reclaimable | Hugo's `resources/_gen/` |
| Browser/App Cache | `browser-app-cache` | reclaimable | Chrome, Edge, Firefox caches |
| Recycle Bin | `recycle-bin` | review | `$Recycle.Bin` |
| Temp Files | `temp-files` | reclaimable | Your and Windows' Temp folders and `/tmp`, without the folders apps keep there on purpose. The command deletes only items older than a week |
| Claude Code Data | `claude-code-data` | info | Claude Code's session data in `Temp/claude`: carved out of Temp, shown for context, never in a delete command |
| Docker | `docker` | info | Docker data directories, and Docker Desktop's `docker_data.vhdx` wherever it was moved (the suggestion explains how to compact it) |
| WSL | `wsl` | info | WSL virtual disks (`ext4.vhdx`), wherever the distro is installed, and WSL's own system distro (`WSL/system.vhd`) |
| App Disk Images | `app-disk-images` | info | Disk images a Store app keeps in its data folder (`AppData/Local/Packages/<app>`), such as the Claude desktop app's VM. The app manages them, so there is no delete command |
| Virtual Machine Disks | `virtual-machine-disks` | review | `.vhdx`, `.avhdx`, `.vhd`, `.vmdk`, `.vdi` and `.qcow2` files of 100 MB or more that aren't WSL's, Docker's or an app's. The suggestion shows how to check which ones VMs use and which are mounted |
| Hibernation File | `hibernation-file` | review | `hiberfil.sys` (suggests `powercfg /h off`) |
| Visual Studio Installer Cache | `visual-studio-installer-cache` | review | `C:\ProgramData\Microsoft\VisualStudio\Packages`, without the installer's own `_` folders (`_Instances` holds each installation's state). The suggestion turns the cache off in the Visual Studio Installer |
| Windows Upgrade Leftovers | `windows-upgrade-leftovers` | review | `Windows.old`, `$Windows.~BT`, `$Windows.~WS` |
| Crash Dumps | `crash-dumps` | reclaimable | Any `.dmp` file of 100 MB or more (`MEMORY.DMP`, process dumps), minidumps, crash dumps and error reports |
| Tagged Caches | `tagged-caches` | reclaimable | Any other folder its tool tagged as a cache with a [`CACHEDIR.TAG`](https://bford.info/cachedir/) file (pytest, mypy, ruff, ...), wherever it is |

Package caches are found in their default places, and also where an environment variable moved them: `NUGET_PACKAGES`, `NUGET_HTTP_CACHE_PATH`, `npm_config_cache`, `YARN_CACHE_FOLDER`, `PIP_CACHE_DIR`, `UV_CACHE_DIR`, `GRADLE_USER_HOME` (its `caches` and `wrapper/dists`), `-Dmaven.repo.local` in `MAVEN_OPTS`, `GOMODCACHE`, `GOCACHE`, `GOPATH` (its `pkg/mod`), `CARGO_HOME` (its `registry` and `git`), `CYPRESS_CACHE_FOLDER` and `PLAYWRIGHT_BROWSERS_PATH`. On Windows, a variable saved with `setx` counts even in a terminal opened before it was set. The description of such a cache names the variable, e.g. "npm package cache (moved with npm_config_cache)".

The text report adds up the cleanup suggestions per kind: safe to reclaim, needs review, and shown for context.

Each folder is counted once: when one match contains another (a `__pycache__` inside a `.venv`, nested `node_modules`, the `.git` and build output of a duplicate clone), only the outer one is reported.

`--category` takes the ids (or the category names) to report only some of these. It filters the list; it doesn't change which category a folder belongs to, so `--category python-cache` doesn't list a `__pycache__` inside a `.venv`.

## Build from source

```bash
dotnet build
dotnet test
dotnet run --project src/DiskScout -- --path C:\
```

## License

MIT
