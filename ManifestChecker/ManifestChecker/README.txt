Manifest checker v1.1 by !votekickPanda - local web tool

Build (this folder must sit in the repository root, next to the core library folder):
  cd ManifestChecker
  dotnet build -c Release
(app.ico must be in this folder: it is used as the exe icon.)

Run:
  ManifestChecker.exe              opens the browser at http://localhost:5757
  ManifestChecker.exe 6000         use another port
  ManifestChecker.exe --no-browser

Starting a new copy closes the previous one automatically.

Usage:
  1) The game loads automatically at start (use "Load game" after changing the GTA V folder).
  2) Set the folder with ymap/ytyp files or DLC .rpf archives ("Open folder..." / "Open RPF...", or paste a path) -> "Scan".
     If the scanned folder (or archive) has a _manifest.ymf, the "ytyp" number on each card is the real count of
     items in its itypDepArray (marked "manifest"); without a manifest it is computed from the entities.
     The card also shows which ytyp the props need but the manifest lacks ("not in manifest"), and which manifest
     items no found prop uses ("unused").
  3) "Libraries..." (header) = extra folders and .rpf archives that are only used to read prop names
     (and, with the checkbox, to find missing ytyp files). Add > Folder... or RPF file(s)...
     Priority: scanned folder, game files, then the list from top to bottom.
  4) "Close" in the page header stops the server and closes the tab and the console.

Settings (paths, libraries, key) are stored in settings.json next to the exe.
