# Addon upgrade, archive reading and folder swap (`Editor/Sdk/`)

"Project → Tools → Quantum → Upgrade Quantum from archive…" replaces the whole addon from its own zip or tgz (DEC-150,
[below](#upgrade-the-addon)). Only BCL types. Every file is inside `#if TOOLS` (editor builds only), namespace
`Quantum.Editor`. The pinned release subset `Sdk/` is not updated from the editor: the SDK update is a build tool of
this repository, `tools/sdk-update.cs`, which compiles `QuantumArchive` and `QuantumFolderSwap` from this folder
(`tools/Sdk/README.md`, I045). Design: `docs/architecture/project-layout.md` (PL) section 5.

| Type | Does |
|---|---|
| `QuantumArchive` | Reads a zip or a gzip tar in memory and checks every entry (the entry checks below); returns the entries the caller selects. Reusable for any archive from outside. |
| `QuantumFolderSwap` | `Replace(folder, staging, previous, files)`: writes the files to a hidden staging folder and swaps it in by two renames, undoing the first when the second fails. Shared by the upgrade and the SDK update tool. |
| `QuantumAddonUpgrader` | `Upgrade(archivePath)` for the open project's `res://addons/quantum`, `Upgrade(archivePath, addonDir)` for any addon folder: replaces the addon from its zip or tgz. |
| `QuantumAddonUpgradeResult` | Error (or success), the archive and the number of files of the new addon. `ToString()` is what the editor prints. |
| `QuantumAddonUpgradeDialog` | The upgrade entry's file dialog: runs the upgrade on the chosen zip or tgz and prints the result. |

`QuantumEditorPlugin` adds the "Quantum" submenu under Project → Tools in `_EnterTree` and removes it in `_ExitTree`
(Godot frees the submenu); it also owns the dialog.

## Reading an archive

`QuantumArchive.Read(stream, archiveName, select, ref remaining)` reads a zip with `ZipArchive`, or a gzip tar with
`GZipStream` and `TarReader` (.NET's own, no other program), checks every entry, and only then returns the contents of
the files whose `/`-separated path `select` accepts. `remaining` is a byte budget shared by an archive and the
archives read from inside it (`MaxTotalBytes` to start). In a zip, unselected entries are not decompressed; a tar is
one compressed stream, so every entry's size counts against the budget, read or not. In a tar, regular files are
files, a directory entry is checked and skipped, a pax global header (archive metadata, as `git archive` writes) is
skipped, and every other type (symbolic and hard links, devices, fifos) refuses the archive.

## Entry checks

An archive is input from outside (an addon archive here, a Quantum release and its two engine archives in the SDK
update tool), so every entry is checked, selected or not, and one failing entry refuses the whole archive:

- the path is relative: no leading `/` or `\`, no `:` (drive or stream), no empty, `.` or `..` segment (`\` counts as
  a separator), no control character, no Windows device name (`CON`, `NUL`, `COM1`, ...), no segment ending in a dot
  or a space;
- the entry is a regular file: in a zip, a Unix mode other than a regular file (a symbolic link, a device) or the DOS
  directory attribute on a file name is refused, and a directory entry (a name ending in `/`) must be empty and is
  skipped; in a tar, the entry types above;
- no name appears twice, and no two written files differ only in case;
- no entry is read beyond 64 MB, and no more than 512 MB in total, whatever sizes a zip declares (a tar's sizes are
  exact);
- a damaged archive (a cut-off or corrupt zip, gzip or tar) is refused.

## Upgrade the addon

The addon ships as a zip and a tgz of `addons/quantum/` (DEC-150), packed by the check script from the files git
tracks (`tools/README.md`); every file of either is under `addons/quantum/`, so extracting it into a game folder is
the first install. "Upgrade Quantum from archive…" takes one of them and:

1. reads the whole archive in memory with `QuantumArchive` (every entry check above; a file starting with the gzip
   magic bytes is a tgz) and refuses it, writing nothing, when a file is outside `addons/quantum/`, when
   `addons/quantum/plugin.cfg` is missing, or when two paths differ only in case;
2. writes the files to the hidden `addons/.quantum-upgrade/`, renames `addons/quantum/` to `addons/.quantum-previous/`
   and the new folder to `addons/quantum/` (`QuantumFolderSwap`; a failed rename leaves the old addon), then deletes
   the previous folder.

The new addon is exactly the archive: a file the old one had and the archive has not is gone, and so is anything
written into the old addon, `bin/` and `obj/` included (edits inside the addon are lost, by contract). Nothing outside
`addons/quantum/` is written, apart from the two hidden helper folders, which are gone afterwards: the game's code,
`QuantumUser/`, `Quantum.Dotnet/`, `project.godot` and the game `.csproj` stay as they are. Then rebuild the game and
restart the editor, which still runs the old addon's code until then.

The swap fails, and the old addon stays, when another program holds a file in `addons/quantum/` open (Windows refuses
the rename). A running headless Godot 4.7.2 editor with the plugin loaded holds none: the check's `AddonUpgrade` step
upgrades the editor's own addon (the game's assemblies load from `.godot/mono/`, the addon's DLLs are copied there by
the build). A windowed editor has not been measured yet.

## Threading

Editor main thread. The upgrade is synchronous (the addon: 527 files, a 7 MB zip, well under a second). The archive
and swap types have no state shared between calls and run on the caller's thread.

## Invariants

- A refused or failed upgrade leaves `addons/quantum/` as it was; a successful one leaves it exactly as the archive
  says. No upgrade writes outside `addons/quantum/` except its two hidden helper folders in `addons/`, which a
  finished upgrade deletes.

## How to test

`project/tests/Sdk/QuantumAddonUpgradeSuite` (headless runner, run by `tools/check.cs`) on temporary projects
with crafted archives, and the check's `AddonUpgrade` steps on the packed addon in a running editor.

| Case | Proves |
|---|---|
| `UpgradeReplacesOnlyTheAddon` | from a zip and from a tgz: the addon is exactly the archive's files (a stale file gone), and every file and folder outside it, another addon included, is unchanged; no helper folder is left |
| `RefusesArchivesThatAreNotTheAddon` | zip and tgz with a file outside `addons/quantum/` (also `addons/quantumx/`), without `plugin.cfg`, with two paths that differ only in case, or with `..`: refused, nothing changed |
| `FailedSwapLeavesOldAddon` | a file of the old addon held open makes the swap fail: reported, nothing changed |
| check step `upgrade: the running editor upgrades its addon from the tgz and the zip` | a built copy of the Quantum Starter demo, its addon with a stale and a changed file, opened in the headless editor: `tests/Upgrade/AddonUpgradeCheck.cs` upgrades the editor's own addon from the packed tgz, then the zip; each succeeds and changes nothing outside the addon, and the addon ends up equal to the zip byte for byte |
| check steps after it | the upgraded demo builds, `--quantum-codegen --quantum-bake` leaves its `Generated/`, asset index and bake outputs as committed, and it plays headless |

```bash
dotnet run tools/check.cs -- --godot <Godot zip> --suite QuantumAddonUpgradeSuite
dotnet run tools/check.cs -- --godot <Godot zip> --suite AddonUpgrade
```
