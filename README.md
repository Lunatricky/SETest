# SETest

Space Engineers script test runner for the Lunatricky scripts (Flight Systems, Combat Systems, Hive Systems, GPS Manager, System Manager, Railgun-GAU).

**Stage 1:** Push and the deploy watcher. Check, Unit and History are placeholders for the next stage.

It puts the script MDK deployed into the programmable block of your test blueprints, stamps it with the commit it came from, optionally clears the script's own Custom Data, and deletes `bp.sbcB5` so the game loads the new version.

## Build and publish

- Visual Studio 2022 (".NET desktop development" workload), C# on .NET Framework 4.8. No NuGet packages.
- Open `SETest.sln` in VS 2022, or run:

  ```powershell
  powershell -ExecutionPolicy Bypass -File tools\publish.ps1
  ```

  This builds Release with the VS 2022 msbuild (found with vswhere) and copies the output to `C:\Users\Morto\Tools\SETest`. An existing `settings.json` and `setest.log` there are kept. If SETest is running from the destination, publish asks its window to close first.

The script projects themselves still build in VS 2019 (MDK 1.4 minify only runs there).

## Portable

One folder: `SETest.exe`, `SETest.Core.dll`, `settings.json`, `setest.log`. Nothing goes in the registry and there is no installer. Delete the folder to remove it.
`settings.json` is created with defaults on first run.

## Projects and `setest.json`

`settings.json` only holds global options and the list of open project folders (`ProjectFolders`). Each script project describes itself in a `setest.json` at its MDK project root, next to the `.csproj`:

```json
{
  "code": "FS",
  "name": "Flight Systems",
  "pbTag": "[FS]",
  "deploy": "Flight Systems",
  "repo": "..",
  "customData": ["Flight Systems", "Toggles", "FS_*"],
  "ownsWholePbCustomData": false,
  "blockTags": ["[FS_home]"],
  "testsDir": "tests",
  "notes": "free text"
}
```

| Field | Meaning |
|---|---|
| `code` | Short code (1-6 letters/digits). Used in `TEST-<code>-*` blueprint names and in the build stamp. |
| `name` | Display name. |
| `pbTag` | Text in a programmable block's name that marks the script's block. Default `[<code>]`. |
| `deploy` | Folder name under `IngameScripts\local` (MDK writes `<folder>\script.cs`), or a full path to a folder or a `script.cs`. |
| `repo` | Optional git folder, absolute or relative to the manifest. Default: the git root above the manifest. |
| `customData` | INI section names the script owns, exact (case-insensitive) or with `*`/`?`, e.g. `FS_*`. |
| `ownsWholePbCustomData` | The script's own PB keeps non-INI Custom Data. Clearing empties that PB's Custom Data completely (target PB only). |
| `blockTags` | Name tags the script looks for on other blocks (informational). |
| `testsDir` | Folder with test definitions (later stage). |

In the window use **Add project…** (pick the folder; if there is no `setest.json` a small form creates one, pre-filled from the `.csproj` name and the detected deploy folder) and **Close project** (removes it from the list only; no files are deleted). From the command line: `setest project add|remove|list`.

Scripts must keep their Custom Data in their own named INI sections so that clearing one script's data never touches another's. See `Shared/TESTING.md` in the MD files repo.

## Usage

`SETest.exe` with no arguments opens the window. The watcher starts with the window and runs only while it is open (there is a toggle; `WatcherOnWithWindow` in `settings.json` turns the automatic start off). With arguments it is a command line tool:

```text
setest list [--code FS] [--blueprint NAME]          TEST-* blueprints (or one) and their programmable blocks
setest list [--name TEXT] [--since 2026-12-01|7d|12h|2w] [--sort name|created|changed|size|grids|blocks|gridsize]
            [--reverse] [--has-pb] [--tagged] [--detail] [--no-refresh]
                                                    table of every blueprint from the index (see "Blueprint index")
setest index [--rebuild]                            refresh bpindex.json; only changed blueprints are re-parsed
setest push <code> [--blueprint NAME] [--clear-customdata] [--wipe-all-customdata] [--all]
                   [--pick NAME|#INDEX[,...]] [--force] [--script FILE] [--dry-run]
setest copy <source> --code FS --setup DockShip [--force]
setest watch [--clear-customdata]
setest project list
setest project add <folder> [--create [--code X] [--name N] [--pb-tag T] [--deploy D] [--sections "A;B;C"] [--owns-pb-data]]
setest project remove <code>
setest roundtrip [--blueprint NAME | --all]     read-only formatting check
setest config                                   settings path and the open projects
```

Exit codes: `0` ok, `1` error, `2` needs a decision (`--pick`, `--all` or `--force`), `3` no blueprints matched.

### Test blueprints and tags

- Push targets blueprints named `TEST-<code>-<setup>` (for example `TEST-FS-Dock`). `--blueprint`, or **Other blueprint…** in the window, picks any blueprint.
- In a blueprint, the programmable block whose name contains the project's `pbTag` (for example `PB [FS]`) gets the script.
- If no block has the tag, the window shows a picker with each block's name, grid and current script stamp. Shift-click a range, Ctrl-click to add or remove, Ctrl+A for all. Each chosen block gets ` <pbTag>` added to its name (once) and is found automatically from then on. The CLI lists the blocks and exits with code 2 unless `--pick` is given (`--pick #0,#2` or `--pick #0 --pick #2`).
- If any chosen block already holds another script's stamp (`// CS ...`), you're asked once, with every such block listed (`--force` on the CLI).
- If several blocks carry the tag, you're asked whether to push to all of them or to choose some (`--all` or `--pick` on the CLI).

### Blueprint index and the "Other blueprint…" picker

**Other blueprint…** opens a grid of every blueprint with the columns Name, Created (folder creation time), Last changed (write time of `bp.sbc`), Size on disk (whole folder), Grid size (Small / Large / Mixed), Grids, Blocks and Scripts (tagged programmable blocks with their stamp, such as `FS 45adcf1`, plus a count of untagged PBs; a block is tagged when its name contains the `pbTag` of an open project). Click a header to sort (click again to reverse). Filters: name (substring, case-insensitive), created and changed date ranges, size range in MB (0 = no upper limit), "Has PB" and "Has tagged PB". Double-click or Select to push into the chosen blueprint.

Parsing 1,200+ blueprints takes a few seconds, so the results are cached in `bpindex.json` next to the exe (path + `bp.sbc` mtime + `bp.sbc` size is the key). The picker shows the cache instantly and refreshes in the background, re-parsing only blueprints whose `bp.sbc` changed; folder size and creation time are re-read each time because they are cheap. The window also refreshes the index when it opens. The cache is disposable: delete it, or run `setest index --rebuild`, and it is rebuilt. `setest list` uses the same index (`--no-refresh` skips the refresh and answers from the cache).

**Make test copy** (button or right-click) copies a selected blueprint to `TEST-<code>-<setup>`. You choose the script (from the open projects) and a setup name (letters, digits and dashes only). The whole folder is copied, including `thumb.png`; `bp.sbcB5` is not. The copy's ShipBlueprint `Id Subtype` is rewritten to the new name so the game does not confuse it with the original. `DisplayName` is left alone: in local blueprints it is the author, not the blueprint name. The source folder is never written to (the copy is hashed against it). If the destination already exists you are asked to confirm; a backup of the existing copy is made first. After the copy, a block picker opens so you can tag and push right away, or Skip. CLI: `setest copy <source> --code FS --setup DockShip [--force]`.

### What a push does

1. Backs up `bp.sbc` and `bp.sbcB5` to `%APPDATA%\SpaceEngineers\Blueprints\_setest-backup\<name>\<yyyyMMdd-HHmmss>\`.
2. Adds the stamp line `// <code> <shortsha> <branch>` from git in the script's repo, with ` +dirty` if the repo has uncommitted changes (an untracked `setest.json` doesn't count). An older stamp line is replaced.
3. Writes the script into `<Program>` with proper XML escaping. The rest of the file is kept byte-for-byte (`setest roundtrip` checks this).
4. Optionally clears Custom Data (stored in each block's `MyModStorageComponent` under key `74de02b3-…`):
   - `--clear-customdata` (window: "Clear this script's Custom Data"): on every block, parses the Custom Data as INI and removes only the sections the manifest lists. Other sections, a non-INI preamble and all other text stay byte for byte. If nothing is left the entry is emptied. With `ownsWholePbCustomData` the target PB's Custom Data is emptied entirely.
   - `--wipe-all-customdata` (window: "Wipe ALL Custom Data", asks for confirmation, one push only): empties every block's Custom Data, including other scripts'. The watcher never does this.
5. Deletes `bp.sbcB5`.
6. Reads the file back and checks the script and the tag. If that check fails, the backup is restored.

Everything is logged to `setest.log` next to the exe and to the window's log pane.

### Watcher

`setest watch`, or the **Watcher** toggle in the window, watches the MDK deploy folder (and any full-path deploy a manifest names). When a project's `script.cs` changes and settles, it pushes the script to every `TEST-<code>-*` blueprint that already has a tagged block. It never asks questions: untagged blueprints and blocks that hold another script are skipped and logged.

## Self-test

```powershell
powershell -ExecutionPolicy Bypass -File tools\selftest.ps1
```

This runs in a sandbox under `%TEMP%\setest-selftest` with its own settings and project manifests, plus one copy of a small real blueprint named `TEST-FS-SetestSelftest`. Both are removed afterwards (the sandbox is kept for inspection). No real blueprint or manifest is edited.

## Layout

- `src\SETest.Core`: settings, manifests, git stamp, blueprint XML, INI sections, push, watcher. Shared by both front ends.
- `src\SETest`: `Program.cs` (window or CLI), `Cli.cs`, `MainForm.cs`, `Dialogs.cs`, `Theme.cs`.
- `tools\publish.ps1`, `tools\selftest.ps1`.
