# SE Blueprint Organizer

Organizes Space Engineers blueprints and keeps the scripts inside them up to date: library with folders and families, duplicates, snapshots (History), script updates for the Lunatricky scripts (Flight Systems, Combat Systems, Hive Systems, GPS Manager, System Manager, Railgun-GAU) and for Steam Workshop scripts, static and runtime tests, and a command line (`bpo`).

Every write to a `bp.sbc` snapshots the blueprint folder to `Blueprints\.history` first, checks the result after writing, and restores the snapshot when the check fails. Nothing is deleted without a snapshot, and notes-file edits and moves are the only writes that take none.

## What is in the window

Top tabs: **Library**, **Duplicates**, **Projections**, **History**, **Publish**. **Tools** holds the push and watch window, Open settings.json and Open log (bpo.log).

- **Library**: every blueprint under `BlueprintsDir` (the local folder), at any folder depth. `.history` is skipped. A folder with a `bp.sbc` is a blueprint; its subfolders are not scanned. Left: the folder tree (**All blueprints**, then the top-level folders; clicking a folder lists that folder and clears the script filter). Middle: blueprints grouped by family, with a **Status** column (Exact duplicate, Near duplicate, Canonical, Missing .sbcB5, Outdated .sbcB5, Notes file unreadable, Error), the scripts each carries (current ✓ or behind ↑) and optional thumbnails. Only the ▸ / ▾ arrow of a family title collapses it. Right: the **Scripts** panel.
- **Scripts panel** ("Select scripts to filter blueprints"): select any number of scripts and the library is filtered at once. **All of them** (default) lists blueprints that carry every selected script (AND), **Any** lists blueprints that carry at least one. Only the check box of a script turns it on or off as a filter; a click on the rest of the row just highlights it (right-click, **Find blueprints** and **Remove from list** act on the highlighted row). This is the same for local scripts and for Steam **Workshop** scripts: a local script is matched by the project code (the PB tag, the build stamp or the notes file's `scripts`), a Workshop script by the `workshopLinks` recorded in the blueprint's notes file. The radio buttons **All / Local / Workshop** choose which scripts are listed. **Clear** unselects everything. Right-click or double-click a script for **Find blueprints using this script…**, **Update linked blueprints…** and **Remove from list…** (projects only). **Add project…** and **Remove from list** manage the projects (see below).
- **Search boxes**: every search box (blueprints, scripts, the Find blueprints and project finder dialogs, the blueprint picker) is the same control with a small **✕** inside on the right. It sits inside the box, clear of the right border, and shows only while there is text; clicking it clears the text, applies the empty filter again and puts the cursor back in the box. **Esc** in the box clears it too (an empty box leaves Esc to the dialog).
- **Details** (double-click a blueprint): **Blueprint notes (bpo-notes.json)** (family, version, source path relative to local, scripts, tags, notes, canonical), the scripts on the blueprint against the local build, and the actions: Update scripts, Apply recipe (only with a recipe.json), Static test, Runtime test, Assign script to PBs, Projections, Compare, Set thumbnail, Export preview JPG, Snapshot now, Move, Delete, Delete stale .sbcB5.
- **Update scripts**: snapshot → push the local build into the tagged PBs (projected copies too) → fill only the *missing* keys of the script's own Custom Data sections from `recipe.json` (player values and key order kept) → read back and check → restore from the snapshot if the check fails. Without a `recipe.json` the recipe steps are skipped, not errors. Options: reset the script's own sections to the recipe defaults (off by default: player values stay), wipe all Custom Data on the script PBs, overwrite PBs stamped by another project. Blueprints with no tagged PB are skipped. **Update all selected** does this for each selected blueprint on its own (own snapshot, own result).
- **Static test** only reads: the notes file, that tagged PBs hold a script, the recipe's groups / blocks / Custom Data (default setup Full), INI defaults only right after a fresh install, and other scripts' sections in a script PB flagged for manual review. **Runtime test** is a checklist you work through by hand in a test world; selecting all of it records `tested` in the notes file.
- **Duplicates**: exact = same grid hash (block types, subtypes, positions, orientation, paint and skin per grid, projections included; names, owners, ids, programs and Custom Data ignored). Near = two different grids that share EntityIds, whatever the blueprints are called: any shared grid EntityId, or at least 30 % of the smaller blueprint's block EntityIds (and at least 3). **Half-size cut:** the pair only counts when the smaller blueprint has at least 50 % of the larger one's blocks, so a small blueprint reused inside a much bigger build is not flagged. A copy you kept building on keeps the ids it was copied with, so this finds those copies even after a rename; similar names alone (V2, dates, copy, (n), _1) still group blueprints into a family in the Library but are no longer flagged as near duplicates. Near groups are built around a baseline (canonical, else newest) so a chain of copies does not become one huge group; Block count is used for this cut, for sorting and to show the difference. `bpindex.json` keeps a small sketch of each blueprint's block ids for this (index version 4, rebuilt once after the update); the matcher is pluggable. `bpo dupes --compare-old` shows what the old name rule found and the new rule finds. The baseline of a group says which copies it has. v10: the tab lists the same families as the Library (name rules and notes-file families), only the ones that hold an exact or near duplicate. Every version of the family is shown; copies are marked **Exact duplicate** / **Near duplicate** with the reason in **Why**, the baseline (◆, canonical else newest) is marked and never selected. A near match with another name is listed under its baseline's family (Why also names its own family). **Select all duplicates** selects every copy in every listed family, **Select duplicates in this family** the ones of the highlighted row's family; a family's box does the same (click again to clear). **Select all exact copies** and **Select none** stay. Nothing is deleted until **Snapshot and delete selected** (one snapshot per blueprint in `.history` first); `bpo dupes --families` prints the same view. **Subgrid parts (v12):** a blueprint whose grids are a subset of another blueprint's grids (or, when the other one has more grids and at least 1.1 times the blocks, at least 80 % of its block ids are in it) is a **part** of the fuller blueprint, not a duplicate. Example: "Turret 4 railgun hinge part" is only the top subgrid of "Turret 4 railgun" (1 of 3 grids). The fuller blueprint is always kept, even if older; the part is shown as **Part of X** in its own colour (Why "only the subgrid(s) of X (n of m grids)") and is never selected by **Select all duplicates**. A duplicate group whose baseline would be a part moves its baseline to the full blueprint. `bpo dupes --parts` lists every part with its full blueprint.
- **v10 window layout**: the blueprint search box sits above the folder tree, under the explanation text (it is not in the top bar any more). A row of buttons above a table keeps 12 px of free space below it (`UiLayout.ButtonGap`, applied by `HeadLayout` on every tab and on the Find / Add project dialogs); no tab sets its own head height. **Add project…** and **Remove from list** are at the bottom of the scripts panel, under **Rescan Workshop folder**.
- **Selecting several blueprints** (Library table): Ctrl-click adds or removes a row, Shift-click selects a range, Ctrl+A selects all; the subtitle shows how many are selected. The row menu then acts on the whole selection: **Update scripts…**, **Static test…**, **Snapshot now** and **Delete (snapshot first)…**; with exactly two selected, **Compare the two selected…**. Actions that need one blueprint (details, assign, move, projections, export, open folder) are hidden. A selected family row stands for all its versions. The check boxes of the script view (Update all selected) are separate and unchanged.
- **Remove from list for a Workshop script** (button or right-click) hides it in the scripts panel: its id goes into `HiddenWorkshop` in settings.json. Nothing is deleted and no blueprint link is touched. **Tools > Show hidden Workshop scripts** brings them back. Hidden scripts are left out of Find blueprints for all Workshop scripts.
- **Projections**: every blueprint with nested projections (a projector inside a projected grid that holds another projection; they bloat the file and slow the game) with count, nested blocks, estimated size and file size. Select all / Select none, search, column sorting, and **Clear nested projections (n)** runs the projection cleaner (nested only) on the selected blueprints: one snapshot per blueprint first, a progress bar, then a summary. CLI: `bpo projections --library`, `bpo clean-projections --library [--pick a,b] [--yes] [--dry-run]`.
- **History**: snapshots in `Blueprints\.history\<family>\` (7-Zip when `7z.exe` is found, else Zip; verified before it counts). Each has a json beside it (trigger, path when taken, sizes, the script's own Custom Data when Update scripts took it). **Restore** snapshots the current folder first; **Restore as a copy** puts it next to the original; **Restore notes** brings back only the notes file. Every write to a blueprint folder (bp.sbc, the notes file `bpo-notes.json`, thumb.png, a preview JPG written into the folder) takes a snapshot first. Retention per family: the latest snapshot of the family's newest blueprint (newest by bp.sbc time) is kept and, when the blueprint just changed is not that newest one, also the latest snapshot of that blueprint, so at most 2 (`SnapshotsPerFamily`, default 2). The exceptions: one delete of several blueprints of a family keeps all of their snapshots until the family's next snapshot, and a family whose blueprints are all deleted keeps its newest 2 snapshots. There is no 30-day purge and no separate backup folder.
- **Publish**: the plan for publishing a blueprint (canonical, scripts current and tested, clean test Custom Data, thumbnail, copy to a ready folder). Available now: the thumbnail step. `thumb.png` stays PNG in the blueprint folder; **Export preview JPG** (details page, library row menu, this tab) and `bpo thumb <blueprint> --workshop-jpg [--out file.jpg]` write a JPG under 2 MB (the Steam preview limit) at the highest resolution that fits: quality starts at 90 and steps down to 60, then the picture is scaled down. Nothing is uploaded from here; publishing stays in the game.
- **bp.sbcB5**: the game reads `bp.sbcB5` first for local blueprints. **Missing or outdated .sbcB5** filters the library to blueprints where it is missing (harmless: the game writes it the next time it loads the blueprint) or older than `bp.sbc` (the game can then load the old content). **Delete stale bp.sbcB5…** snapshots first, then removes it so the game rebuilds it.
- **Assign script to PBs**: lists a blueprint's programmable blocks (projections included). Tagging resets the PB's name to its default block name and adds the project tag (`Programmable Block [FS]`); a PB that carries another project's tag asks first (CLI: `--force`).
- **Projection cleaner**, **Compare** (block by block, two blueprints or a snapshot against the blueprint now), **Missing notes files** (**Restore**) and **Move** (updates the source paths other notes files name) are in the details page and the library row menu.
- **Workshop scripts**: the **Workshop** radio lists the scripts you subscribed to on Steam. **Find blueprints using this script…** fingerprints the PBs and lists likely matches; **Update selected** writes Script.cs into the PBs (snapshot first, .sbcB5 deleted, checked) and records the link in the blueprint's notes file (`workshopLinks`). **Record link only** records the link without writing `bp.sbc` (no snapshot). **Unlink selected** removes links (notes file only). PB names and Custom Data are never changed for Workshop scripts. States: `linked · up to date`, `linked · workshop script updated`, `linked · code changed` (listed, not selected), `linked · PB missing`. CLI: `bpo workshop links|link|unlink|update-linked`, `bpo find-blueprints <code | ws:id> [--update | --mark]` (`find-grids` is the same command under its old name).
- **Workshop list-wide actions** are buttons above **Add project** and **Remove from list**, which sit last, at the bottom of the panel under **Rescan Workshop folder** (not in the item menus): **Update titles from Workshop** and **Rescan Workshop folder**. **Find blueprints for all Workshop scripts…** (next to **Find blueprints using it**) does one pass over every blueprint and every subscribed script, reusing the fingerprint cache, and shows the results in the same window grouped by script: exact and likely matches selected, possible ones listed but not selected, a select all per script, and one action to record the links (**Record links only**) or update the scripts. A blueprint matched by several scripts is selected only under its best match. Before scanning it counts exact and near duplicates and blueprints with nested projections and, if there are any, suggests **Clean up first** (opens the Duplicates or Projections tab) or **Continue anyway**; nothing is shown when the library is clean. CLI: `bpo find-blueprints --all-workshop [--mark | --update] [--include-possible] [--yes] [--dry-run]`. In every Find blueprints window **Select all** selects exact, likely and the other categories shown; **Select all likely** selects only the likely ones.
- **Scripts panel sort**: a combo under the filter box sorts by Name, Blueprints using it (local: tagged blueprints; Workshop: blueprints with a recorded link) or Date (local: last edited source file; Workshop: update date); the choice is saved in settings.json (`ScriptsSort`).
- **Families, keep / delete**: a family is every version of one blueprint: the notes file's `family`, else a name rule (`Ship_2`, `Ship (3)`, `Ship - Copy`, `Ship v2` all belong to `Ship`). Canonical blueprints, blueprints another notes file names as its source and the last version of a family are never deleted. Deleting snapshots the folder to `.history` first (`bpo deleted list|restore <name>`); `keep-newest`, `keep` and `delete-older` print the plan (exit 2) unless `--yes` is given.

## Build and publish

- Visual Studio 2022 (".NET desktop development" workload), C# on .NET Framework 4.8. No NuGet packages. Open `SEBlueprintOrganizer.sln`, or run:

  ```powershell
  powershell -ExecutionPolicy Bypass -File tools\publish.ps1
  ```

  `tools\publish.ps1` builds Release with the VS 2022 msbuild (found with vswhere), **runs the unit tests (a failing test stops the publish)**, lays the folder out in `publish\SEBlueprintOrganizer`, zips it to `publish\SEBlueprintOrganizer-<version>-<date>.zip` and deploys it to your own copy, `C:\Users\Morto\Tools\SEBlueprintOrganizer` (`-Dest` changes it; `-NoDeploy` only builds and zips; `-SkipTests` skips the tests). A running copy in the destination is asked to close first. The destination's `data\` is never overwritten. When it has no `data\` yet, the settings, index, titles and log are **copied** from an older copy (`-CarryFrom`, default `C:\Users\Morto\Tools\SETest`; that folder is only read, never changed).
- The script projects themselves still build in VS 2019 (MDK 1.4 minify only runs there).

## Install and update

1. Download `SEBlueprintOrganizer-<version>-<date>.zip` and unzip it anywhere you can write to (for example `C:\Users\you\Tools`). Everything is in the one folder `SEBlueprintOrganizer`; there is no installer and nothing goes in the registry. Delete the folder to remove the app.
2. Start `SEBlueprintOrganizer.exe`. **Windows SmartScreen** may say "Windows protected your PC" because the exe is not signed. Choose **More info → Run anyway**. The warning appears once per downloaded copy.
3. If the zip came from the internet, Windows marks every file inside as blocked, which can trigger that warning on each file. Unblock the zip **before** you unzip it: right-click the zip → **Properties** → select **Unblock** → OK. Or in PowerShell: `Unblock-File .\SEBlueprintOrganizer-<version>-<date>.zip` (or `Get-ChildItem -Recurse <folder> | Unblock-File` after unzipping).
4. **Updating**: close the app, unzip the new version over the old folder and overwrite. **Your settings and caches live in `data\` and are not in the zip**, so they are kept. A `bpo` command line works from the same folder (`bpo.exe` is a copy of the app exe).

## Portable layout and data

One folder. The app files are at the top: `SEBlueprintOrganizer.exe`, `bpo.exe` (the command line name), their `.config` files and `SEBlueprintOrganizer.Core.dll`. **Everything the app writes goes into `data\` next to the exe**, created on the first run:

| File in `data\` | What |
|---|---|
| `settings.json` | global options and the list of open project folders (`ProjectFolders`); created with defaults on first run |
| `bpindex.json` | cache of the parsed blueprints (disposable: `bpo index --rebuild`) and of every notes file, to restore one the game dropped |
| `workshop-titles.json` | titles of Steam Workshop scripts |
| `bpo.log` | the log (Tools → Open log (bpo.log)) |

On the first run, a `settings.json`, `bpindex.json`, `workshop-titles.json` or `bpo.log` found next to the exe (from an older layout) is moved into `data\` (a file already in `data\` wins and the other one is left alone). If the exe's folder is not writable (for example under `Program Files`), the app uses `%LOCALAPPDATA%\SEBlueprintOrganizer` instead and logs that. `bpo config` prints the data folder in use.

Data stored with the blueprints and projects: `bpo-notes.json` next to each `bp.sbc` (the blueprint's notes file) and `blueprint-organizer.json` at each project's MDK root.

## Migrating from the old file names (one time)

Before this version the files were `setest-bp.json` (next to each `bp.sbc`), `setest.json` (in each project folder) and `setest.log`. There is no fallback to the old names any more; run this once:

```powershell
bpo migrate --dry-run     # counts what would be renamed, changes nothing
bpo migrate               # does it
bpo migrate --app-folder "C:\path\to\another\copy"   # also moves that copy's data files into its data\
```

It renames every `setest-bp.json` under the Blueprints folder to `bpo-notes.json`, every `setest.json` in the project folders of `settings.json` to `blueprint-organizer.json`, moves the data files next to the exe (and next to each `--app-folder`) into `data\` and renames `setest.log` to `bpo.log`, then refreshes the notes cached in `bpindex.json`. Nothing is overwritten: when the new name already exists next to the old one both stay and it is reported as a conflict (exit 2). The manifest renames are plain renames on disk: in a git repo the old file shows as deleted and the new one as untracked; commit them yourself. Run it twice and the second run finds nothing. Take a copy of `Blueprints\local` first if you want a way back. Old snapshot archives in `.history` still contain `setest-bp.json` inside; they are not rewritten and age out with the retention.

## Projects and `blueprint-organizer.json`

`settings.json` only holds global options and the list of open project folders. Each script project describes itself in a `blueprint-organizer.json` at its MDK project root, next to the `.csproj`:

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

In the window use **Add project…** (pick the folder; if there is no `blueprint-organizer.json` a small form creates one, pre-filled from the `.csproj` name and the detected deploy folder) and **Remove from list** (removes the project from the list only; no files, blueprints or snapshots are deleted, and its manifest stays in the project folder). **Project code (PB tag, build stamp, TEST-<code>)** is the one short code the script uses everywhere. From the command line: `bpo project add|remove|list`. There are no script groups: a blueprint that needs several scripts carries several tags, and selecting several scripts in the Scripts panel filters by all of them.

Scripts must keep their Custom Data in their own named INI sections so that clearing one script's data never touches another's. See `BlueprintOrganizer/TESTING.md` in the MD files repo.

## Usage

`SEBlueprintOrganizer.exe` with no arguments opens the window. With arguments it is a command line tool (`bpo help` prints everything):

```text
bpo lib [--code FS[,CS] [--any]] [--folder F] [--name TEXT] [--missing-b5]   the library
bpo list [--code FS] [--blueprint NAME]          TEST-* blueprints (or one) and their programmable blocks
bpo list --name TEXT [--since 2026-12-01|7d|12h|2w] [--sort name|created|changed|size|grids|blocks|gridsize]
            [--reverse] [--has-pb] [--tagged] [--family F] [--tag T] [--detail] [--no-refresh]
bpo index [--rebuild]                            refresh bpindex.json; only changed blueprints are re-parsed
bpo push <code> [--blueprint NAME] [--clear-customdata] [--wipe-all-customdata] [--all]
                   [--pick NAME|#INDEX[,...]] [--force] [--script FILE] [--dry-run]
bpo copy <source> --code FS --setup DockShip [--force]
bpo watch [--clear-customdata]
bpo project list | add <folder> [--create ...] | remove <code>
bpo notes show|set|missing|restore|forget <blueprint>     the blueprint notes (bpo-notes.json)
bpo family list|show|canonical|tag|keep-newest|keep|delete-older ...
bpo deleted list | restore <name>
bpo check-setup | apply-setup <blueprint> [--code FS] [--setup NAME] ...
bpo find-blueprints <CODE | ws:<id>> [--update | --mark] ...   blueprints that use a script
bpo find-blueprints --all-workshop [--mark | --update] ...   every blueprint against every subscribed Workshop script
bpo dupes [--compare-old|--families] | projections --library | clean-projections --library ...
bpo workshop links|link|unlink|update-linked ...
bpo update | static-test | history | restore | snapshot | dupes | compare | projections | thumb | b5 | move | delete | pbs | tag ...
bpo roundtrip [--blueprint NAME | --all]         read-only formatting check
bpo config                                       data folder, settings path and the open projects
bpo migrate [--dry-run] [--app-folder DIR[;DIR]] one-time rename to the current file names
```

Exit codes: `0` ok, `1` error, `2` needs a decision (`--pick`, `--all`, `--force`, `--yes`), a plan waiting for `--yes`, a conflict in `bpo migrate`, or a setup with required items missing, `3` no blueprints matched.

### Test blueprints and tags

- Push targets blueprints named `TEST-<code>-<setup>` (for example `TEST-FS-Dock`). `--blueprint`, or **Other blueprint…** in the window, picks any blueprint.
- In a blueprint, the programmable block whose name contains the project's `pbTag` (for example `PB [FS]`) gets the script.
- If no block has the tag, the window shows a picker with each block's name, grid and current script stamp. Shift-click a range, Ctrl-click to add or remove, Ctrl+A for all. Each chosen block gets ` <pbTag>` added to its name (once) and is found automatically from then on. The CLI lists the blocks and exits with code 2 unless `--pick` is given (`--pick #0,#2` or `--pick #0 --pick #2`).
- If any chosen block already holds another script's stamp (`// CS ...`), you're asked once, with every such block listed (`--force` on the CLI).
- If several blocks carry the tag, you're asked whether to push to all of them or to choose some (`--all` or `--pick` on the CLI). Copies inside projector projections don't count here (see "Projectors").

### Projectors

A projector block stores whole grids in the blueprint (`Projector > ProjectedGrids > MyObjectBuilder_CubeGrid`, older files `ProjectedGrid`), and a projected grid can hold another projector. Programmable blocks in those grids are real PBs as far as SE Blueprint Organizer is concerned: the missile a MotherShip prints carries its own PB, and it must run the same MissileGuidance build as the live missile.

- Every reader (push, the picker, `list`, the blueprint index, check/apply setup, the watcher) walks projections recursively, in file order, so PB numbers (`#0`, `#1`, ...) are the same everywhere. A projected PB is shown with its location, for example `in: Projector "Missile Bay" > grid H2 Missile`; nested ones chain (`Projector "A" > grid X > Projector "B" > grid Y`).
- Pushing to a tag updates every PB carrying it, live and projected. Projected copies never trigger the "several blocks are tagged" question; only two or more live tagged PBs do.
- When you pick a live PB (picker or `--pick`), projected PBs with the same name (the projector's copy of it) are tagged and pushed with it. The result lists them as `... (in Projector "X" > grid Y)`.
- `--clear-customdata` cleans projected PBs too. A projector's own Custom Data is read only from its own `ComponentContainer`, never from the blocks inside its projection.
- Grids and blocks counts in the index, and `blocks` / `grids` / `groups` items in a recipe, count only built grids. Add `"inProjection": true` to a recipe item to also look inside projections. `pbTags` and `customData` items do reach projected PBs that carry the tag.
- Untouched parts of the file stay byte for byte (the self-test strips the PBs and compares the rest before and after push and apply).

### The notes file (`bpo-notes.json`)

Each blueprint SE Blueprint Organizer copies, pushes to or updates gets a small `bpo-notes.json` next to `bp.sbc`: family, version, canonical flag, scripts, tags, source (the blueprint it was copied from), notes, the last push per script (sha, branch, dirty, time, tested yes/no/unknown; a new push resets tested) and `workshopLinks`. Edit it in the details page (**Blueprint notes**) or with `bpo notes set`. Notes-file edits take no snapshot; the snapshots in `.history` keep earlier versions of it, and **Restore notes** brings one back.

The game may drop unknown files when it re-saves a blueprint (Ctrl+B). SE Blueprint Organizer keeps a copy of every notes file in `data\bpindex.json`; when one disappears, the top bar shows "N blueprint notes files missing" and **Restore** writes it back from the index, or from the newest snapshot (`bpo notes missing` / `restore` / `forget`). A notes file that exists but cannot be read shows **Notes file unreadable** in the Status column; it is never overwritten without asking. Without a notes file, family and version fall back to name rules.

### Recipes (`recipe.json`): Check setup / Apply setup

A project can keep a `recipe.json` next to its `blueprint-organizer.json` (it may stay untracked: an untracked `recipe.json` doesn't make the stamp `+dirty`). It describes, per setup name, what a `TEST-<code>-<setup>` blueprint needs:

```json
{ "code": "FS", "setups": { "DockShip": {
    "description": "large ship with a forward connector",
    "grids":  [ { "name": "Test Station", "static": true } ],
    "blocks": [ { "type": "Connector", "name": "Ship Connector" }, { "type": "Cockpit", "required": false },
                { "type": "PB", "count": 2, "inProjection": true } ],
    "groups": [ { "name": "Thrusters", "minBlocks": 4 } ],
    "pbTags": [ { "pbName": "PB [FS]" } ],
    "customData": [ { "section": "Params", "text": "Max Speed=100" } ],
    "absentSections": [ { "section": "GPS Library" } ],
    "sidecar": { "family": "TEST-FS-DockShip", "tags": [ "dock-gps" ] } } } }
```

Block items match on `type` (aliases such as PB, LCD, Connector, Timer, Battery), `subtype`, `name`, `nameContains`, `tag`, `group`, `grid` and `count`. `tag` is looked for in the block name by default; `"tagIn"` says where the script reads it: `"name"`, `"customData"` (the tag is a whole Custom Data line, matched exactly like Flight Systems' `HasExactLine`; `"cdMatch": "contains"` matches text anywhere instead), `"either"` (name or Custom Data) or `"both"`. Check setup says which place is missing; Apply setup writes it (the name gets ` TAG` appended, the Custom Data gets the tag as a new last line, existing text untouched, never twice) into existing blocks only, also inside projections, only for required items that set `tagIn` and leave an unambiguous block (`"tagPrefer": "customData"` makes `either` write to the Custom Data instead of the name). Items are required unless `"required": false`. The setup is picked by name from the blueprint name (`TEST-FS-DockShip` → `DockShip`), else `default`, else the only setup.

**Check setup…** (push page or right-click) and `bpo check-setup` are read-only: each item is OK, MISSING, or WRITE (Apply can fix it). **Apply setup** never creates blocks. It makes one backup, then tags PBs (by `pbName`, `--tag FS=#3`, or the picker), adds missing Custom Data sections or missing keys (`--replace-customdata` replaces whole sections), creating the Custom Data storage when a block has none, updates the notes file, re-checks, and restores the backup if the check fails. Custom Data items may only name sections the project owns in `blueprint-organizer.json`.

### Blueprint index and the "Other blueprint…" picker

**Other blueprint…** opens a grid of every blueprint with the columns Name, Created (folder creation time), Last changed (write time of `bp.sbc`), Size on disk (whole folder), Grid size (Small / Large / Mixed), Grids, Blocks and Scripts (tagged programmable blocks with their stamp, such as `FS 45adcf1`, plus a count of untagged PBs; a block is tagged when its name contains the `pbTag` of an open project). Click a header to sort (click again to reverse). Filters: name (substring, case-insensitive), created and changed date ranges, size range in MB (0 = no upper limit), "Has PB" and "Has tagged PB". Double-click or Select to push into the chosen blueprint.

Parsing 1,200+ blueprints takes a few seconds, so the results are cached in `data\bpindex.json` (path + `bp.sbc` mtime + `bp.sbc` size is the key). The picker shows the cache instantly and refreshes in the background, re-parsing only blueprints whose `bp.sbc` changed; folder size and creation time are re-read each time because they are cheap. The window also refreshes the index when it opens. The cache is disposable: delete it, or run `bpo index --rebuild`, and it is rebuilt. `bpo list` uses the same index (`--no-refresh` skips the refresh and answers from the cache).

**Make test copy** (push and watch window) copies a selected blueprint to `TEST-<code>-<setup>`. You choose the script (from the open projects) and a setup name (letters, digits and dashes only). The whole folder is copied, including `thumb.png`; `bp.sbcB5` is not. The copy's ShipBlueprint `Id Subtype` is rewritten to the new name so the game does not confuse it with the original. `DisplayName` is left alone: in local blueprints it is the author, not the blueprint name. The source folder is never written to (the copy is hashed against it). If the destination already exists you are asked to confirm; a snapshot of the existing copy is taken first. After the copy, a block picker opens so you can tag and push right away, or Skip. CLI: `bpo copy <source> --code FS --setup DockShip [--force]`.

### What a push does

(the push and watch window, `bpo push`, `bpo watch`)

1. Snapshots the blueprint folder (`bp.sbc`, `bp.sbcB5`, thumbnails, the notes file) to `Blueprints\.history`.
2. Adds the stamp line `// <code> <shortsha> <branch>` from git in the script's repo, with ` +dirty` if the repo has uncommitted changes (an untracked `blueprint-organizer.json` or `recipe.json` doesn't count). An older stamp line is replaced.
3. Writes the script into `<Program>` with proper XML escaping. The rest of the file is kept byte-for-byte (`bpo roundtrip` checks this).
4. Optionally clears Custom Data (stored in each block's `MyModStorageComponent` under key `74de02b3-…`):
   - `--clear-customdata` (window: "Clear this script's Custom Data (from blueprint-organizer.json)"): on every block, parses the Custom Data as INI and removes only the sections the manifest lists. Other sections, a non-INI preamble and all other text stay byte for byte. If nothing is left the entry is emptied. With `ownsWholePbCustomData` the target PB's Custom Data is emptied entirely.
   - `--wipe-all-customdata` (window: "Wipe ALL Custom Data", asks for confirmation, one push only): empties every block's Custom Data, including other scripts'. The watcher never does this.
5. Deletes `bp.sbcB5`.
6. Reads the file back and checks the script and the tag. If that check fails, the snapshot is restored.

Everything is logged to `data\bpo.log` and to the window's log pane.

### Watcher

`bpo watch`, or the **Watcher** toggle in the push and watch window, watches the MDK deploy folder (and any full-path deploy a manifest names). When a project's `script.cs` changes and settles, it pushes the script to every `TEST-<code>-*` blueprint that already has a tagged block. It never asks questions: untagged blueprints and blocks that hold another script are skipped and logged. It also pushes into tagged PBs inside projector projections.

## Tests

Organizer tests never touch the real local folder:

```powershell
tests\SEBlueprintOrganizer.Core.Tests\bin\Debug\SEBlueprintOrganizer.Core.Tests.exe          # unit tests, scratch under %TEMP%\bpo-tests
powershell -ExecutionPolicy Bypass -File tools\bpo-selftest.ps1     # CLI flow in %TEMP%\bpo-sandbox, real blueprints copied read-only; includes bpo migrate
powershell -STA -ExecutionPolicy Bypass -File tools\bpo-gui-shots.ps1   # window captures of the sandbox to %TEMP%\bpo-shots
```


## v12

- **v12 search on Duplicates, History and Projections.** Each tab's head row starts with the shared `SearchBox` (✕ and Esc clear). Every word must appear in the name, family, folder or Why / action text. Duplicates: a family whose name matches is shown whole, otherwise only its matching rows; collapsed families are opened while searching.
- **v12 Abort.** Batch delete (Duplicates tab, Families dialog) and clearing nested projections run in the background with progress "n of m" and an **Abort** button in the status strip. Abort stops after the blueprint being worked on finishes (each one is snapshot-then-write), then a summary lists done, skipped and not started. The CLI: Ctrl+C does the same for `bpo delete`, `bpo clean-projections --library` and `bpo family delete-older/keep` (exit code 3 when stopped).
- **v12 Cancel.** Every dialog that offers actions has a **Cancel** button that does nothing (Esc and ✕ are Cancel too); Yes/No-style message boxes were replaced by `ChoiceDialog`. `bpo dialog-audit` checks every dialog.

## v12b: "Docked in X" and filters on Duplicates, History and Projections

- **"Docked in X".** A blueprint that is only a subgrid part of a much bigger build with a *different* name/family (for example "Atmo medium miner" inside "Areion") gets the status **Docked in X** in its own colour. It stays listed in its own family, is never offered for deletion and is never selected automatically (not by "Select all duplicates" and not by "Select all older versions"). Only same-family cases (such as "Turret 4 railgun hinge part" in "Turret 4 railgun") stay **Part of X**, with the full blueprint kept.
- **The full blueprint is listed alongside.** Wherever a part or a docked blueprint is shown in a family, the full blueprint is listed in that family too, as a "full" row (status **Full blueprint (kept)**), even when it belongs to another family.
- **CLI.** `bpo dupes --parts` prints the counts `same family ("Part of"): n   different family ("Docked in"): m`. In the families output, docked rows are labelled `DOCK` and companion rows `full`.
- **Filters…** On the Duplicates, History and Projections tabs a **Filters…** button sits right after the search box. The button shows how many filters are active ("Filters… (n)"). Each active filter appears as a removable label ("Type: docked in   ✕") on the same row, right after the button; click a label to remove that filter. The head row keeps its 12 px gap to the table.
  - **Duplicates:** Type (exact, near, older version, part of, docked in), Matched by (grid or blocks), Folder (local or Workshop), and **Selected only**.
  - **History:** Action (edit, delete, move, notes, restore), a date range (from / to), and **Blueprint no longer exists**.
  - **Projections:** Nesting depth (1, 2, 3 or more), Projectors (1, 2–5, 6 or more), Projected grid size (Small, Large, Mixed) and Folder (local or Workshop).
  - Filters are combined with each other and with the search text (all must match). The "Clear all filters" entry in the drop-down resets them.

## Layout

- `src\SEBlueprintOrganizer.Core`: settings (`AppSettings.cs`), file locations (`AppPaths.cs`), `Migration.cs`, manifests, git stamp, blueprint XML (`Blueprint.cs`, streaming readers `BlueprintInfo.cs`, `BlueprintIndex.cs`, `BlueprintScan.cs` on the shared projector-aware walker `BlueprintWalk.cs`), INI sections, push (`Pusher.cs`, `PusherNotes.cs`), watcher, `Sidecar.cs` (the notes file), `Families.cs`, `Recipe.cs`, `Plural.cs`. Shared by both front ends.
- `src\SEBlueprintOrganizer`: `Program.cs` (window or CLI), `Cli.cs` + `CliMore.cs` + `CliFind.cs`, `MainForm.cs` + `MainFormMore.cs` (push and watch window), `Dialogs.cs` + `DialogsMore.cs`, `SearchBox.cs` (the shared search box), `Theme.cs`.
- `src\SEBlueprintOrganizer.Core\Organizer`: `Library.cs` (nested scan, codes, grid hash, name normalising, duplicates, move/delete), `LibraryView.cs` (folder / script filters), `HistoryStore.cs` (snapshots), `ScriptUpdate.cs`, `StaticTest.cs`, `WorkshopScripts.cs`, `WorkshopLinks.cs`.
- `src\SEBlueprintOrganizer\Organizer`: `OrganizerForm.cs` + `OrganizerViews.cs` + `OrganizerScripts.cs` (main window, details, duplicates, history, scripts panel), `OrganizerDialogs.cs`; `CliOrganizer.cs` for the organizer commands.
- `tests\SEBlueprintOrganizer.Core.Tests`: console test runner.
- `tools\publish.ps1`, `tools\bpo-selftest.ps1`, `tools\bpo-gui-shots.ps1`.
