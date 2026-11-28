# Manifest checker v1.1

Manifest checker is a local web tool for GTA V modders by !votekickAlex. It scans a folder or a DLC `.rpf` archive with ymap/ytyp files and reports what a `_manifest.ymf` contains compared with what the props actually need.

## Requirements

- PC version of GTA V
- .NET Framework 4.8, x64
- A browser (the tool starts a local web server)

## Build

This folder must sit in the repository root, next to the `CodeWalker.Core` folder.

```
cd ManifestChecker
dotnet build -c Release
```

`app.ico` must be in this folder: it is used as the exe icon.

## Run

- `ManifestChecker.exe`: opens the browser at http://localhost:5757
- `ManifestChecker.exe 6000`: use another port
- `ManifestChecker.exe --no-browser`: do not open a browser

Starting a new copy closes the previous one automatically.

## Usage

1. The game loads automatically at start. Use "Load game" after changing the GTA V folder.
2. Set a folder with ymap/ytyp files or a DLC `.rpf` archive ("Open folder..." / "Open RPF...", or paste a path), then press "Scan".
   If the scanned folder or archive has a `_manifest.ymf`, the "ytyp" number on each card is the real count of items in its `itypDepArray` (marked "manifest"). Without a manifest it is computed from the entities.
   Each card also shows which ytyp the props need but the manifest lacks ("not in manifest"), and which manifest items no found prop uses ("unused").
3. "Libraries..." (header) adds extra folders and `.rpf` archives used only to read prop names (and, with the checkbox, to find missing ytyp files). Priority: scanned folder, game files, then the list from top to bottom.
4. "Close" in the page header stops the server and closes the tab and the console.

Settings (paths, libraries, key) are stored in `settings.json` next to the exe.

## Download

[Manifest checker v1.1 release](https://github.com/votekickAlex/CodeWalker/releases/tag/ManifestChecker-v1.1)

## Credits

This fork is based on [CodeWalker by dexyfex](https://github.com/dexyfex/CodeWalker). See [Notice.txt](Notice.txt) for license information.
