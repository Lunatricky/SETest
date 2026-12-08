# SE Blueprint Organizer

Space Engineers script test runner for the Lunatricky scripts (Flight Systems, Combat Systems, Hive Systems, GPS Manager, System Manager, Railgun-GAU).

**Stage 1:** Push and the deploy watcher. Check, Unit and History are placeholders for the next stage.

It puts the script MDK deployed into the programmable block of your test blueprints, stamps it with the commit it came from, optionally clears the script's own Custom Data, and deletes `bp.sbcB5` so the game loads the new version.

## SE Blueprint Organizer (v1)

The window is **SE Blueprint Organizer**. The previous window (push, watcher, families) is still there under **Tools > Legacy push / watcher window**.

- **Library**: every blueprint under `BlueprintsDir` (local), at any folder depth. `.history` and `_setest-backup` are skipped, and a folder with a `bp.sbc` is a blueprint (its subfolders are not scanned). Left: the Blueprints folder tree. Right: the **Scripts** panel with counts (exact project codes only, from the sidecar `scripts`, PB stamps and the project's PB tag; free-form tags never count) and **Add project… / Close project**. Middle: blueprints grouped by family with badges (exact / near duplicates, canonical ★, no recipe.json, script current ✓ or behind ↑). Double-click for details.
- **Script view**: pick a script in the Scripts panel on the right. Every blueprint carrying that code is listed with a tick box; **Update all ticked** runs Update scripts on each ticked grid independently (own snapshot, own Custom Data merge, own result).
- **Details**: sidecar editor (family, version, source path relative to local, scripts, tags, notes, canonical), scripts on the grid against the local build, and actions: Update scripts, Apply recipe (only with a recipe.json), Static test / Runtime test, Snapshot now, Move, Delete.
- **Update scripts**: snapshot → push the local build into the tagged PBs (projected copies too) → fill only the *missing* keys of the script's own Custom Data sections from recipe.json (player values and key order kept) → read back and check → restore from the snapshot if the check fails. Without a recipe.json the recipe steps and INI defaults are skipped, not errors. Options: reset own sections (open decision), wipe all Custom Data on the script PBs, overwrite PBs stamped by another project. Grids with no tagged PB are skipped.
- **Static test** only reads: sidecar, tagged PBs hold a script, the recipe's groups / blocks / Custom Data (default setup Full), INI defaults only right after a fresh install, and other scripts' sections in a script PB flagged for manual review. **Runtime test** is a checklist for now; ticking all records `tested` in the sidecar.
- **Duplicates**: exact = same grid hash (block types, subtypes, positions, orientation, paint and skin per grid, projections included; names, owners, ids, programs and Custom Data ignored). Near = similar names (V2, dates, copy, (n), _1 / _1_1 stripped) and block count within 10 % of the baseline (canonical, else newest). Tick and **Snapshot and delete**; there are no other guards.
- **History**: snapshots in `Blueprints\.history\<family>\` (7-Zip when `7z.exe` is found, else Zip; verified before it counts), newest 1-2 per family (`SnapshotsPerFamily`). Each one has a json beside it (trigger, path when taken, sizes, the script's own Custom Data when Update scripts took it). Restore snapshots the current folder first; Restore as a copy puts it next to the original.
- Every write to a `bp.sbc` (Update scripts, Apply recipe, legacy push, delete, restore) snapshots first. Sidecar-only edits and moves do not.
- Project manifests are now `blueprint-organizer.json`; `setest.json` is still read when the new file is missing. `recipe.json` is optional.
- New settings: `HistoryDir` (empty = `.history` beside local), `SnapshotsPerFamily` (1-2, default 2), `SnapshotFormat` (`auto` | `zip` | `7z`), `SevenZipExe`.
- Workshop prep is a placeholder in v1.

## SE Blueprint Organizer (v2 and the rename)

- **Name**: the app, the window titles, the About box and the Visual Studio solution and projects are **SE Blueprint Organizer** (`SEBlueprintOrganizer.sln`, `SEBlueprintOrganizer.exe`, `SEBlueprintOrganizer.Core.dll`). The command line name is **`bpo`**; `setest.exe` is still built as an alias, so old scripts keep working. The data files are unchanged (`settings.json`, `bpindex.json`, `setest-bp.json`, `setest.log`); project manifests are `blueprint-organizer.json`, with `setest.json` read as a fallback.
- **Assign script to PBs** (details page, library row menu, `bpo pbs`, `bpo tag`): lists the programmable blocks of a blueprint, projections included, with their project tags. Tagging **resets the PB's name to its default block name** ("Programmable Block", "Programmable Block 2" when the game numbers it) and adds the project tag: `Programmable Block [FS]`. A custom name is not kept. If a picked PB carries another project's tag, the window asks before replacing it (a confirmation dialog lists the PB, the tag it carries and the new name); the CLI asks in a console, or exits with 2 when nobody can answer, and `--force` replaces without asking. The script inside the PB is not removed. Snapshot first, checked after the write, restored on failure.
- **Projection cleaner** (details page, `bpo projections`, `bpo clean-projections`): lists projectors and what their projections hold. Clearing removes only the stored projection; the projector block and its settings stay. Default: nested projections only.
- **Compare** (details page, History, Duplicates, `bpo compare`): block-by-block comparison of two blueprints or of a snapshot (A) with the blueprint now (B). Blocks are matched by position inside each grid; grids by name, then order. Exit code 0 = same, 2 = different.
- **Thumbnails**: `thumb.png` stays **PNG** in the blueprint folder and is shown on the details page and in an optional Library column (**Thumbnails** checkbox). **Set thumbnail…** takes a PNG or converts another picture to PNG (snapshot first).
- **Workshop JPG**: **Export Workshop JPG…** (details page, library row menu, Workshop tab) and `bpo thumb <blueprint> --workshop-jpg [--out file.jpg]` write a **JPG under 2 MB** (the Steam Workshop preview limit) from `thumb.png`, at the highest resolution that fits: JPEG quality starts at 90 and steps down by 5 to 60; if the full size still does not fit at 60, the picture is scaled down in 5 % steps and the quality steps start again at 90. Default output `thumb-workshop.jpg` in the blueprint folder (you choose the file in the window); `thumb.png` is never changed. Transparent areas become black.
- **Legacy backups**: the legacy window no longer writes `_setest-backup`. Deletes, Copy-to-test replaces and pushes snapshot to `.history`. **Tools > Import legacy _setest-backup into .history…** (`bpo legacy`, `bpo legacy import --yes`) copies the old backups into `.history` as snapshots with their original names and dates, only into free retention slots. `_setest-backup` is only read, never changed or deleted. Deleted blueprints follow the snapshot retention (newest 2 per family); there is no 30-day window and purge is off.
- **Sortable tables**: every table in the window (Library, details PB list, Duplicates, History, Assign script, Projections, Compare, Legacy import, Update scripts, Tests, the blueprint chooser and the legacy window's tables) sorts when you click a column header; clicking again reverses it, and the header shows the arrow. Numbers, sizes ("1.2 MB", "350 KB / 438 KB"), percentages and dates sort by value. In tables with group rows (Library families, Duplicate groups, families in the blueprint chooser) the groups stay together: groups are ordered by their header row (or first member) and the rows inside a group by the column. The chosen sort stays when the list refreshes or fills in while loading.

## v4: layout, folders, duplicates

- **Layout**: the left pane is only the Blueprints folder tree (**All blueprints**, then `local` and its subfolders). Scripts moved to a panel on the right, with **Add project…** and **Close project** under the list (same steps as the legacy window: pick the MDK folder with the .csproj, create the manifest if it has none; closing only removes it from `settings.json`, nothing is deleted).
- **Folders and scripts**: the list shows either one folder or one script. **Clicking a folder always lists that folder and clears the script filter** (also when you click the folder that is already selected). **Picking a script lists every grid that carries it in all folders** (the tree goes back to All blueprints) and keeps the tick boxes and **Update all ticked**. **No script filter** at the top of the Scripts panel goes back to browsing by folder. One filter at a time was chosen over combining them because the title then always says exactly what the list is, and a folder click can never look like it did nothing.
- **Family titles** in the Library: only the ▸ / ▾ arrow at the left of the title collapses or expands a family; a click anywhere else on the title does nothing. A collapsed family shows ▸ and "collapsed" in its title. Collapsing never touched any file; it only hid the rows on screen.
- **Duplicate status names the copies**: the baseline of a duplicate group now reads "has an exact duplicate: <name>" (or "has 3 exact duplicates: a, b +1 more"). The copy can be in another family, which is why a family with one version could say "has exact duplicates" before.
- **Duplicates family box**: ticking a group's box ticks every grid in it except the newest (by `bp.sbc` time; a canonical ★ blueprint is never ticked either). Unticking clears the group. When only some are ticked (or the newest is ticked by hand) the box shows the mixed state; clicking a mixed box ticks all but the newest again. Nothing is deleted until **Snapshot and delete ticked**.
- **Groups are gone from the window**: no Add group / Edit group, no GROUPS list in the legacy window, no groups in Copy to test or the Setup target list. Groups already in `settings.json` are still read (the watcher and `bpo group` keep working for them); script tags replace them for new work.

## v5: several scripts at once

- **Tick scripts**: the Scripts panel on the right has a tick box on every script. Ticking or unticking filters the list right away (no Ctrl-click needed). **All of them** (default) lists the grids that carry every ticked script (AND); **Any** lists grids that carry at least one. **Clear** unticks everything. The title names the filter, for example `FS + CS · 3 blueprint(s) carry all of [FS], [CS]` (`FS or CS` with Any), and the line under it shows the local build of each script.
- **Folder click** still clears the script filter (all ticks go off) and lists that folder.
- **Update all ticked** works across the ticked scripts in one action: for each ticked grid it updates every ticked script that grid carries (with Any, only the ones it carries). One confirmation summarises it (`5 blueprints × 2 scripts = 10 script updates`, with a per-grid list of the scripts and current stamps), **one snapshot per blueprint** is taken before its first write, all of that grid's scripts are written in one pass and checked, a failed check restores the snapshot, and one results window lists every grid and script. Static test ticked checks the same ticked scripts.
- **CLI**: `bpo update --all-with FS,CS [--any]` (the grids that carry all of them, or any with `--any`; each gets the listed scripts it carries, one snapshot each), `bpo lib --code FS,CS [--any]`, and `bpo update <blueprint> --code FS,CS` as before.

## v6: bp.sbcB5 check and the subfolders toggle

- **bp.sbcB5**: Space Engineers keeps a binary copy `bp.sbcB5` (its protobuf format) next to `bp.sbc`. When it loads or opens a local blueprint it reads `bp.sbcB5` first and only falls back to `bp.sbc` if B5 is missing or unreadable; it then writes B5 from what it read. It compares timestamps only for workshop items.
  - **Missing B5** is harmless: the game writes it the next time it loads or opens the blueprint.
  - **Stale B5** (older than `bp.sbc` by more than 2 seconds) can make the game load the old content.
- The index checks both on every refresh (file times only, not cached, because B5 can change without `bp.sbc` changing). The Library **Status** column shows `NO B5` / `OLD B5`, family headers count them, the **Missing/old B5** checkbox at the top right of the Library lists only those, and the details page explains the state.
- **The app does not write bp.sbcB5.** Writing it would mean using the game's own protobuf serializer and object-builder types (Keen's `MyObjectBuilderSerializerKeen.SerializePB`, protobuf-net) from the game DLLs, which change with game updates; a wrong binary would be read in preference to `bp.sbc`. So the app only reports, and for a stale B5 offers **Delete stale bp.sbcB5…** (details page, row menu): snapshot of the whole folder to `.history` first, confirm, then delete only the stale B5. The game rebuilds it from `bp.sbc` next time. Restore in the History tab puts the old B5 back.
- **CLI**: `bpo b5 check` (read-only list and counts), `bpo lib --missing-b5`, `bpo b5 delete-stale [<blueprint>...] [--yes] [--dry-run]`.
- **Writes and B5**: Update scripts, the legacy push, Assign script and the projection cleaner (and Copy to test) already delete `bp.sbcB5` right after writing `bp.sbc` and check that it is gone, so the game never loads an old binary after an app write. Restores put back the files of the snapshot, B5 included.
- **Subfolders toggle** in the left folder tree, **off by default**: off shows only the top-level folders under local (each lists everything inside it, and shows "+N sub" when it has hidden subfolders); on shows nested subfolders as before. Saved in `settings.json` (`ShowSubfolders`). A selected subfolder that gets hidden keeps filtering the list; its top-level folder is highlighted.

## v6: project finder, workshop scripts, script filters, Find grids

- **Add project** (Organizer **+ Add**, legacy window too) opens a **project finder** instead of the old folder dialog. It scans a folder (default `%USERPROFILE%\source\repos`; **Change…** picks another, which is remembered as `ProjectFinderRoot` in `settings.json`) up to 4 levels deep, skipping `bin`, `obj`, `.git`, `.vs`, `node_modules`, `packages` and dot folders. It lists MDK2 projects (`Mal.Mdk2.PbPackager` package or a `*.mdk.ini`), MDK1 projects (`MDK\MDK.options.props`), and older plain projects (game DLL references and a `Program.cs` with `MyGridProgram`). Each row shows the folder, the code (from the manifest, or the guess the New project form would use), whether a manifest exists, whether the MDK deploy folder exists, and the state. Projects already open are greyed out and cannot be ticked; a code already used by an open project is flagged. Tick rows and press **Add ticked**. A project without `blueprint-organizer.json` gets the New project form. **Browse…** opens the modern Windows folder picker (IFileOpenDialog in folder mode, **Ctrl-click or Shift-click to pick several**), falling back to the old dialog only if that picker is not available.
- **Workshop scripts** are a second group in the Scripts panel (under **LOCAL PROJECTS**, a **WORKSHOP** header, each with a `W` badge). They come from the Steam library that lists Space Engineers (`libraryfolders.vdf` → `steamapps\workshop\content\244850\<id>`) and only items in that library's subscription list (`appworkshop_244850.acf`); `Script.cs` or a `*_legacy.bin` zip holding it. Other libraries that only hold a stale copy from an old install are ignored. `WorkshopContentDirs` in `settings.json` overrides the folders (the self-test uses that). Titles come from `workshop-titles.json` next to the exe (filled by **Get titles from Steam** on the right-click menu / `bpo workshop --titles-from-steam`, which sends only the item ids to Steam's public GetPublishedFileDetails API), else the script's header comment, else `Workshop <id>`. Workshop scripts are not projects: no tag, recipe, Custom Data or tests; they can only be found in grids and have their program replaced. The count next to each one is the number of blueprints holding an exact copy.
- **All / Local / Workshop** above the Scripts panel limits the list (saved as `ScriptsShow`), and **Search scripts** filters by name, code or workshop id. **Blueprint search** was already there: the box in the top bar searches name, family, tag, code and folder, combined with the folder and script filters.
- **Find grids using it…** (button under the Scripts panel, right-click menu, or double-click a workshop script) lists every PB in the library whose program is this script:
  - **exact**: same code with whitespace and the build stamp line ignored (`current`);
  - **build stamp**: the PB's first line names this project (`// FS 1a2b3c4 ...`);
  - **likely / possible**: similar code. Fingerprints are cached per PB in the library index (`bpindex.json`): an exact hash and three small MinHash sketches over C# tokens without comments: 5-token code shingles, identifiers of 4+ characters (keywords dropped) and string literals. Score = the best of the code similarity and the "names" similarity (mean of identifiers and texts when the script has enough texts, else 0.6 × identifiers), so minified or older builds that rename locals still match on their names and texts. Likely ≥ 50 % (ticked), possible ≥ 30 % (listed, not ticked); tiny programs must match on code. The first refresh after this version re-reads blueprints with programs to build the fingerprints (about a minute for 1700 blueprints); after that a search takes well under a second.
  - The dialog has **Show possible matches**, **Tick the likely ones**, **Tick all shown**, **Untick all**; columns for blueprint, PB (projected ones marked), confidence (code / names / texts), match kind, state (tagged, other project's tag, stamp, current) and where.
  - **Local project**: ticked PBs are tagged when they are not (name reset to the default block name + tag, like Assign script) and get the current build with the recipe's missing Custom Data defaults, in one pass per blueprint through the normal Update scripts path. Older versions and untagged copies are included. A PB tagged for another project is never ticked by default; ticking it asks once whether to replace that tag.
  - **Workshop script**: ticked PBs get `Script.cs` as their program; nothing else changes (name, Custom Data). Copies that are already current are not ticked.
  - Either way: **one confirmation** for the whole selection, **one snapshot per blueprint** before its first write, `bp.sbcB5` deleted after the write, the program read back and checked (a failed check restores the snapshot), and **one results window**.
- **CLI**: `bpo project find [<root>]`, `bpo workshop [--titles-from-steam]`, `bpo find-grids <CODE | ws:<id> | title> [--min 0.3] [--script <file>]` (read-only list, `[x]` = ticked by default), and `... --update (--all [--include-possible] | --pick "<blueprint>#<pb>,...") [--replace-tags] [--dry-run] [--yes]`.

## v7: workshop script links recorded in the sidecar

Daniel's decision: the app works standalone, so a workshop script is not marked with a visible tag. Instead the app records in the blueprint's own sidecar (`setest-bp.json`, next to `bp.sbc`) which PB uses which workshop script. The sidecar already existed for this kind of bookkeeping, so no new file was added.

- **Sidecar format**: a new optional array `workshopLinks`, one entry per linked PB:
  ```json
  "workshopLinks": [
    { "workshopId": "9001", "title": "Isy Inventory Sorter", "hash": "de58c61586ff933239c6",
      "linkedAt": "2026-12-08T13:02:05Z", "how": "updated",
      "entityId": "132717232800715776", "name": "Sorter", "pos": "0,0,-1", "pb": 0 }
  ]
  ```
  - `workshopId` / `title`: the Steam Workshop item and its title at the time.
  - `hash`: `ScriptMatch.ExactHash` of the program in the PB when it was linked or last written by the app (stamp line and whitespace ignored).
  - `linkedAt`: UTC time; `how`: `updated` (the app wrote Script.cs) or `marked` (link only).
  - Which PB: `entityId` (the PB's EntityId), then `name` + `pos` (block Min x,y,z; `projection` for a PB inside a projector), with `pb` (#N) as a last hint. Resolution order: EntityId (if exactly one PB has it), name + position + projection, name alone only if the PB has no recorded position, stored #N if its name still matches. Otherwise the PB counts as missing.
  - Existing sidecar fields are kept. An older build of the app reads such a sidecar fine but ignores `workshopLinks`, so links are only used by this version or newer.
- **Recording**: Find grids → **Update ticked** on a workshop script writes Script.cs (snapshot first, B5 deleted, checked) and records/refreshes the link in the same step. **Mark only, don't update** records the link in the sidecar only: no bp.sbc write, no snapshot. PB names and Custom Data are never changed for workshop scripts.
- **Using the links**:
  - The Scripts panel shows `N linked` for a workshop script when it has recorded links (otherwise the older hint "N with this exact copy").
  - Find grids lists recorded links first with a state: `linked · up to date`, `linked · workshop script updated` (the PB has the linked code, but Script.cs changed since; ticked), `linked · code changed` (the PB's code changed after linking, e.g. edited in game; listed, not ticked), `linked · PB missing`. Unlinked candidates found by the fingerprints are listed below.
  - **Update linked grids…** (right-click a workshop script) updates every linked PB whose workshop script changed, straight from the sidecars, without rescanning. Linked PBs with changed code are left alone.
  - **Unlink ticked** removes the recorded links (sidecar only).
- **Writes**: sidecar-only edits (mark, unlink) take no snapshot, like other sidecar edits. Any bp.sbc write snapshots first and deletes `bp.sbcB5` after writing.
- **CLI**: `bpo workshop links [<ws:id | title>]`, `bpo workshop link <ws:id | title> <blueprint>#<pb>[,...] [--dry-run]`, `bpo workshop unlink <ws:id | title> [<blueprint>[#<pb>],...] [--yes] [--dry-run]`, `bpo workshop update-linked <ws:id | title> [--include-changed] [--yes] [--dry-run]`, `bpo find-grids ws:<id> --mark [--all | --pick ...]`.

## Build and publish

- Visual Studio 2022 (".NET desktop development" workload), C# on .NET Framework 4.8. No NuGet packages.
- Open `SEBlueprintOrganizer.sln` in VS 2022, or run:

  ```powershell
  powershell -ExecutionPolicy Bypass -File tools\publish.ps1
  ```

  This builds Release with the VS 2022 msbuild (found with vswhere) and copies the output to `C:\Users\Morto\Tools\SETest`. An existing `settings.json` and `setest.log` there are kept. If the app is running from the destination, publish asks its window to close first. The solution and projects were renamed from `SETest` to `SEBlueprintOrganizer` (folders `src\SEBlueprintOrganizer`, `src\SEBlueprintOrganizer.Core`, `tests\SEBlueprintOrganizer.Core.Tests`); the repo folder on disk is now `SEBlueprintOrganizer` too (`C:\Users\Morto\source\repos\SEBlueprintOrganizer`).

The script projects themselves still build in VS 2019 (MDK 1.4 minify only runs there).

## Portable

One folder: `SEBlueprintOrganizer.exe` (the window), `bpo.exe` and `setest.exe` (copies of it for the command line: `bpo` is the command name, `setest` the old name kept as an alias), `SEBlueprintOrganizer.Core.dll`, `settings.json`, `setest.log`, `bpindex.json`.

The data files keep their old names and places, so existing settings, caches and sidecars keep working: `settings.json` and `bpindex.json` next to the exe, project manifests `blueprint-organizer.json` (with `setest.json` as fallback), blueprint sidecars `setest-bp.json`. Nothing goes in the registry and there is no installer. Delete the folder to remove it.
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

In the window use **Add project…** (pick the folder; if there is no `setest.json` a small form creates one, pre-filled from the `.csproj` name and the detected deploy folder) and **Close project** (removes it from the list only; no files are deleted). From the command line: `bpo project add|remove|list`.

Scripts must keep their Custom Data in their own named INI sections so that clearing one script's data never touches another's. See `Shared/TESTING.md` in the MD files repo.

## Usage

`SEBlueprintOrganizer.exe` with no arguments opens the window. The watcher starts with the window and runs only while it is open (there is a toggle; `WatcherOnWithWindow` in `settings.json` turns the automatic start off). With arguments it is a command line tool:

```text
bpo list [--code FS] [--blueprint NAME]          TEST-* blueprints (or one) and their programmable blocks
bpo list [--name TEXT] [--since 2026-12-01|7d|12h|2w] [--sort name|created|changed|size|grids|blocks|gridsize]
            [--reverse] [--has-pb] [--tagged] [--detail] [--no-refresh]
                                                    table of every blueprint from the index (see "Blueprint index")
bpo index [--rebuild]                            refresh bpindex.json; only changed blueprints are re-parsed
bpo push <code> [--blueprint NAME] [--clear-customdata] [--wipe-all-customdata] [--all]
                   [--pick NAME|#INDEX[,...]] [--force] [--script FILE] [--dry-run]
bpo copy <source> --code FS --setup DockShip [--force]
bpo watch [--clear-customdata]
bpo project list
bpo project add <folder> [--create [--code X] [--name N] [--pb-tag T] [--deploy D] [--sections "A;B;C"] [--owns-pb-data]]
bpo project remove <code>
bpo roundtrip [--blueprint NAME | --all]     read-only formatting check
bpo config                                   settings path and the open projects

bpo group list | add <code> --name N --members MS,MG,TC [--notes T] [--recipe FILE] [--replace] | remove <code>
bpo push <group> [--blueprint NAME] [--again] [--force] [--clear-customdata]
bpo sidecar show|missing|restore|forget <blueprint>
bpo sidecar set <blueprint> [--family F] [--version V] [--canonical true|false] [--add-tag T] [--remove-tag T]
                   [--scripts FS,MS] [--notes TEXT] [--tested FS=true|false|null]
bpo family list [--name TEXT] [--multi] | show <family> | canonical <blueprint> | tag <family> --add-tag T|--remove-tag T
bpo family keep-newest <family> [--yes] | keep <family> --keep NAME[,NAME] [--yes]
bpo family delete-older <family> --before 2026-11-01 | --older-than 30d [--yes]
bpo deleted list | restore <name> | purge [--yes]
bpo check-setup <blueprint> [--code FS | --group MSL] [--setup NAME]
bpo apply-setup <blueprint> [--code FS | --group MSL] [--setup NAME] [--tag FS=#3] [--replace-customdata] [--dry-run]
bpo list ... [--family F] [--tag T]           table filters on sidecar family and tags
```

Exit codes: `0` ok, `1` error, `2` needs a decision (`--pick`, `--all` or `--force`), a plan waiting for `--yes`, or a setup with required items missing, `3` no blueprints matched.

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

### Groups

A group is a set of scripts tested together, for example `MSL` = MotherShip + MissileGuidance + TargetControl. Groups live in `settings.json` (`Groups`), with a code (1 to 6 letters or digits, not a project code), a name, at least two members, notes and an optional group `recipe.json`. Add them with **Add group…** in the sidebar (right-click to edit or remove) or `bpo group add`.

- `bpo push MSL` (or the group page's Push) pushes each member into every `TEST-MSL-*` blueprint and into the members' own `TEST-<code>-*` blueprints, each to the PBs carrying its own tag. A member with no tagged PB in a blueprint is skipped (tag one with Apply setup); a member whose tagged PBs already hold this clean commit is reported current (`--again` pushes anyway). Overwriting another script still asks.
- The watcher covers groups: when MG's deploy changes, it is pushed into the `TEST-MSL-*` blueprints too (only into PBs tagged `[MG]`).
- **Make test copy** lists groups next to projects (`bpo copy <src> --code MSL --setup Launch`).

### Blueprint sidecar (`setest-bp.json`)

Each blueprint SE Blueprint Organizer copies or pushes to gets a small `setest-bp.json` next to `bp.sbc`: family, version, canonical flag, scripts, tags, source (the blueprint it was copied from), notes, and the last push per script (sha, branch, dirty, time, tested yes/no/unknown; a new push resets tested). Edit it with **Edit sidecar…** (push page, blueprint picker) or `bpo sidecar set`. The old file is backed up to `BackupDir\<blueprint>\setest-bp-<stamp>.json` on every change.

The game may drop unknown files when it re-saves a blueprint (Ctrl+B). SE Blueprint Organizer keeps a copy of every sidecar in `bpindex.json`; when one disappears, the top bar shows "N missing sidecar(s)" and **Restore** writes it back from the index, or from the newest backup (`bpo sidecar missing` / `restore` / `forget`). Without a sidecar, family and version fall back to name rules.

### Families, keep / delete, and deleted backups

A family is every version of one blueprint: the sidecar's `family`, else a name rule (`Ship_2`, `Ship (3)`, `Ship - Copy`, `Ship v2`, `Ship_2_1` all belong to `Ship`). **Blueprints & families…** (top bar) shows them grouped, newest first, with a ★ on the canonical one; "2+ versions only" hides single blueprints. Actions: **Keep newest**, **Keep selected as canonical**, **Delete older…**, **Edit sidecar…**, **Restore sidecar** (CLI: `bpo family ...`).

Deleting never removes a folder without a checked backup: each folder is zipped to `BackupDir\_deleted\` (the default BackupDir is `%APPDATA%\SpaceEngineers\Blueprints\_setest-backup`), the zip is verified, recorded in `_deleted\deleted.json` with an expiry, and only then removed. The confirm step lists every folder, its size and the zip size estimate. Zips are kept `DeletedBackupDays` days (default 30) and purged when the window opens (or `bpo deleted purge --yes`). `bpo deleted restore <name>` brings one back. Canonical blueprints, blueprints another sidecar names as its source, and the last version of a family are never deleted. On the CLI, `keep-newest`, `keep` and `delete-older` only print the plan (exit 2) unless `--yes` is given.

### Recipes (`recipe.json`): Check setup / Apply setup

A project can keep a `recipe.json` next to its `setest.json` (it may stay untracked: an untracked `recipe.json` doesn't make the stamp `+dirty`). It describes, per setup name, what a `TEST-<code>-<setup>` blueprint needs:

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

Block items match on `type` (aliases such as PB, LCD, Connector, Timer, Battery), `subtype`, `name`, `nameContains`, `tag`, `group`, `grid` and `count`. `tag` is looked for in the block name by default; `"tagIn"` says where the script reads it: `"name"`, `"customData"` (the tag is a whole Custom Data line, matched exactly like Flight Systems' `HasExactLine`; `"cdMatch": "contains"` matches text anywhere instead), `"either"` (name or Custom Data) or `"both"`. Check setup says which place is missing; Apply setup writes it (the name gets ` TAG` appended, the Custom Data gets the tag as a new last line, existing text untouched, never twice) into existing blocks only, also inside projections, only for required items that set `tagIn` and leave an unambiguous block (`"tagPrefer": "customData"` makes `either` write to the Custom Data instead of the name). Items are required unless `"required": false`. The setup is picked by name from the blueprint name (`TEST-FS-DockShip` → `DockShip`), else `default`, else the only setup. A group uses its own recipe file, or merges its members' setups of the same name.

**Check setup…** (push page or right-click) and `bpo check-setup` are read-only: each item is OK, MISSING, or WRITE (Apply can fix it). **Apply setup** never creates blocks. It makes one backup, then tags PBs (by `pbName`, `--tag FS=#3`, or the picker), adds missing Custom Data sections or missing keys (`--replace-customdata` replaces whole sections), creating the Custom Data storage when a block has none, updates the sidecar, re-checks, and restores the backup if the check fails. Custom Data items may only name sections the project owns in `setest.json`.

### Blueprint index and the "Other blueprint…" picker

**Other blueprint…** opens a grid of every blueprint with the columns Name, Created (folder creation time), Last changed (write time of `bp.sbc`), Size on disk (whole folder), Grid size (Small / Large / Mixed), Grids, Blocks and Scripts (tagged programmable blocks with their stamp, such as `FS 45adcf1`, plus a count of untagged PBs; a block is tagged when its name contains the `pbTag` of an open project). Click a header to sort (click again to reverse). Filters: name (substring, case-insensitive), created and changed date ranges, size range in MB (0 = no upper limit), "Has PB" and "Has tagged PB". Double-click or Select to push into the chosen blueprint.

Parsing 1,200+ blueprints takes a few seconds, so the results are cached in `bpindex.json` next to the exe (path + `bp.sbc` mtime + `bp.sbc` size is the key). The picker shows the cache instantly and refreshes in the background, re-parsing only blueprints whose `bp.sbc` changed; folder size and creation time are re-read each time because they are cheap. The window also refreshes the index when it opens. The cache is disposable: delete it, or run `bpo index --rebuild`, and it is rebuilt. `bpo list` uses the same index (`--no-refresh` skips the refresh and answers from the cache).

**Make test copy** (button or right-click) copies a selected blueprint to `TEST-<code>-<setup>`. You choose the script (from the open projects) and a setup name (letters, digits and dashes only). The whole folder is copied, including `thumb.png`; `bp.sbcB5` is not. The copy's ShipBlueprint `Id Subtype` is rewritten to the new name so the game does not confuse it with the original. `DisplayName` is left alone: in local blueprints it is the author, not the blueprint name. The source folder is never written to (the copy is hashed against it). If the destination already exists you are asked to confirm; a backup of the existing copy is made first. After the copy, a block picker opens so you can tag and push right away, or Skip. CLI: `bpo copy <source> --code FS --setup DockShip [--force]`.

### What a push does

1. Backs up `bp.sbc` and `bp.sbcB5` to `%APPDATA%\SpaceEngineers\Blueprints\_setest-backup\<name>\<yyyyMMdd-HHmmss>\`.
2. Adds the stamp line `// <code> <shortsha> <branch>` from git in the script's repo, with ` +dirty` if the repo has uncommitted changes (an untracked `setest.json` doesn't count). An older stamp line is replaced.
3. Writes the script into `<Program>` with proper XML escaping. The rest of the file is kept byte-for-byte (`bpo roundtrip` checks this).
4. Optionally clears Custom Data (stored in each block's `MyModStorageComponent` under key `74de02b3-…`):
   - `--clear-customdata` (window: "Clear this script's Custom Data"): on every block, parses the Custom Data as INI and removes only the sections the manifest lists. Other sections, a non-INI preamble and all other text stay byte for byte. If nothing is left the entry is emptied. With `ownsWholePbCustomData` the target PB's Custom Data is emptied entirely.
   - `--wipe-all-customdata` (window: "Wipe ALL Custom Data", asks for confirmation, one push only): empties every block's Custom Data, including other scripts'. The watcher never does this.
5. Deletes `bp.sbcB5`.
6. Reads the file back and checks the script and the tag. If that check fails, the backup is restored.

Everything is logged to `setest.log` next to the exe and to the window's log pane.

### Watcher

`bpo watch`, or the **Watcher** toggle in the window, watches the MDK deploy folder (and any full-path deploy a manifest names). When a project's `script.cs` changes and settles, it pushes the script to every `TEST-<code>-*` blueprint that already has a tagged block. It never asks questions: untagged blueprints and blocks that hold another script are skipped and logged. It also pushes into the `TEST-<group>-*` blueprints of every group the project belongs to, and into tagged PBs inside projector projections.

## Self-test

```powershell
powershell -ExecutionPolicy Bypass -File tools\selftest.ps1
```

This runs in a sandbox under `%TEMP%\setest-selftest` with its own settings and project manifests, plus one copy of a small real blueprint named `TEST-FS-SetestSelftest`. The groups, sidecar, families, recipes, watcher-with-group and projector sections use sandbox copies of real blueprints (`-ProjSource`, default `H2 Missile_1`, provides a projector holding a PB; a nested projection is built from it). Both are removed afterwards (the sandbox is kept for inspection). No real blueprint or manifest is edited.

Organizer tests (never touch the real local folder):

```powershell
tests\SEBlueprintOrganizer.Core.Tests\bin\Debug\SEBlueprintOrganizer.Core.Tests.exe          # unit tests, scratch under %TEMP%\bpo-tests
powershell -ExecutionPolicy Bypass -File tools\bpo-selftest.ps1     # CLI flow in %TEMP%\bpo-sandbox, real blueprints copied read-only
powershell -STA -ExecutionPolicy Bypass -File tools\bpo-gui-shots.ps1   # window captures of the sandbox to %TEMP%\bpo-shots
```

## Layout

- `src\SEBlueprintOrganizer.Core`: settings, manifests, git stamp, blueprint XML (`Blueprint.cs`, streaming readers `BlueprintInfo.cs`, `BlueprintIndex.cs`, `BlueprintScan.cs` on the shared projector-aware walker `BlueprintWalk.cs`), INI sections, push (`Pusher.cs`, `PusherGroups.cs`), watcher, `Groups.cs`, `Sidecar.cs`, `Families.cs`, `Recipe.cs`. Shared by both front ends.
- `src\SEBlueprintOrganizer`: `Program.cs` (window or CLI), `Cli.cs` + `CliMore.cs`, `MainForm.cs` + `MainFormMore.cs`, `Dialogs.cs` + `DialogsMore.cs`, `Theme.cs`.
- `src\SEBlueprintOrganizer.Core\Organizer`: `Library.cs` (nested scan, codes, grid hash, name normalising, duplicates, move/delete), `HistoryStore.cs` (snapshots), `ScriptUpdate.cs` (Update scripts), `StaticTest.cs`.
- `src\SEBlueprintOrganizer\Organizer`: `OrganizerForm.cs` + `OrganizerViews.cs` (main window, details, duplicates, history), `OrganizerDialogs.cs`; `CliOrganizer.cs` for the organizer commands.
- `tests\SEBlueprintOrganizer.Core.Tests`: console test runner.
- `tools\publish.ps1`, `tools\selftest.ps1`, `tools\bpo-selftest.ps1`, `tools\bpo-gui-shots.ps1`.
