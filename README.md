# SETest

Space Engineers script test runner for the Lunatricky scripts (Flight Systems, Combat Systems, Hive Systems, GPS Manager, System Manager, Railgun-GAU).

**Stage 1 (this version):** Push and the deploy watcher. Check, Unit and History are placeholders for the next stage.

It puts the script MDK deployed into the programmable block of your test blueprints, stamps it with the commit it came from, optionally clears Custom Data, and deletes `bp.sbcB5` so the game loads the new version.

## Build and publish

- Visual Studio 2022 (".NET desktop development" workload), C# on .NET Framework 4.8. No NuGet packages.
- Open `SETest.sln` in VS 2022, or run:

  ```powershell
  powershell -ExecutionPolicy Bypass -File tools\publish.ps1
  ```

  This builds Release with the VS 2022 msbuild (found with vswhere) and copies the output to `C:\Users\Morto\Tools\SETest`. An existing `settings.json` and `setest.log` there are kept. Close SETest and stop the watcher before publishing.

The script projects themselves still build in VS 2019 (MDK 1.4 minify only runs there).

## Portable

One folder: `SETest.exe`, `SETest.Core.dll`, `settings.json`, `setest.log`. Nothing goes in the registry and there is no installer. Delete the folder to remove it.
`settings.json` is created with defaults on first run.

## Usage

`SETest.exe` with no arguments opens the window. With arguments it is a command line tool:

```text
setest list [--code FS] [--blueprint NAME] [--all]
setest push <code> [--blueprint NAME] [--clear-customdata [targets|all]] [--all]
                   [--pick NAME|#INDEX] [--force] [--script FILE] [--dry-run]
setest watch [--clear-customdata [targets|all]]
setest roundtrip [--blueprint NAME | --all]     read-only formatting check
setest config                                   settings path and script map
```

Exit codes: `0` ok, `1` error, `2` needs a decision (`--pick`, `--all` or `--force`), `3` no blueprints matched.

### Script codes

| Code | Script | Repo | Deploy (`%APPDATA%\SpaceEngineers\IngameScripts\local\...`) |
|---|---|---|---|
| FS | Flight Systems | `FlightSystems` | `Flight Systems\script.cs` |
| CS | Combat Systems | `Combat Systems` | `Combat Systems\script.cs` |
| HS | Hive Systems | `SmartGridAI` | `SmartGridAI\script.cs` |
| GPS | GPS Manager | `FlightSystems` | `GPS Manager\script.cs` (project not created yet) |
| SM | System Manager | `FlightSystems` | `System Manager\script.cs` (project not created yet) |
| RG | Railgun-GAU | `Railgun-GAU` | `Railgun GAU\script.cs` |

Edit `settings.json` to change any of these.

### Test blueprints and tags

- Push targets blueprints named `TEST-<code>-*` (for example `TEST-FS-Dock`). `--blueprint`, or **Other blueprint…** in the window, picks any blueprint.
- In a blueprint, the programmable block whose name contains `[<code>]` (for example `PB [FS]`) gets the script.
- If no block has the tag, the window shows a picker with each block's name, grid and current script stamp. The chosen block gets ` [<code>]` added to its name and is found automatically from then on. The CLI lists the blocks and exits with code 2 unless `--pick` is given.
- If the chosen block already holds another script's stamp (`// CS ...`), you're asked to confirm (`--force` on the CLI).
- If several blocks carry the tag, you're asked whether to push to all of them or one (`--all` on the CLI).

### What a push does

1. Backs up `bp.sbc` and `bp.sbcB5` to `%APPDATA%\SpaceEngineers\Blueprints\_setest-backup\<name>\<yyyyMMdd-HHmmss>\`.
2. Adds the stamp line `// <code> <shortsha> <branch>` from git in the script's repo, with ` +dirty` if the repo has uncommitted changes. An older stamp line is replaced.
3. Writes the script into `<Program>` with proper XML escaping. The rest of the file is kept byte-for-byte (`setest roundtrip` checks this).
4. Optionally clears Custom Data, either on the target programmable blocks only or on every block. Custom Data is stored in each block's `MyModStorageComponent` under key `74de02b3-…`.
5. Deletes `bp.sbcB5`.
6. Reads the file back and checks the script and the tag. If that check fails, the backup is restored.

Everything is logged to `setest.log` next to the exe and to the window's log pane.

### Watcher

`setest watch`, or the **Watcher** toggle in the window, watches the MDK deploy folder. When a known `script.cs` changes and settles, it pushes the script to every `TEST-<code>-*` blueprint that already has a tagged block. It never asks questions: untagged blueprints and blocks that hold another script are skipped and logged.

To start it with Windows, put a shortcut in the Startup folder (see below). Nothing adds it automatically.

```powershell
$s = (New-Object -ComObject WScript.Shell).CreateShortcut("$env:APPDATA\Microsoft\Windows\Start Menu\Programs\Startup\SETest watcher.lnk")
$s.TargetPath = "$env:USERPROFILE\Tools\SETest\SETest.exe"; $s.Arguments = "watch"
$s.WorkingDirectory = "$env:USERPROFILE\Tools\SETest"; $s.WindowStyle = 7; $s.Save()
```

## Self-test

```powershell
powershell -ExecutionPolicy Bypass -File tools\selftest.ps1
```

This runs in a sandbox under `%TEMP%\setest-selftest` with its own settings, plus one copy of a small real blueprint named `TEST-FS-SetestSelftest`. Both are removed afterwards. No real blueprint is edited.

## Layout

- `src\SETest.Core`: settings, git stamp, blueprint XML, push, watcher. Shared by both front ends.
- `src\SETest`: `Program.cs` (window or CLI), `Cli.cs`, `MainForm.cs`, `Dialogs.cs`, `Theme.cs`.
- `tools\publish.ps1`, `tools\selftest.ps1`.
