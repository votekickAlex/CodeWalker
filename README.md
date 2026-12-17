<div align="center">
    <h1>Prop Viewer 2.0.8 by !votekickAlex</h1>
    Desktop tool for browsing GTA:V props.
</div>

One window: categories (ytyp) on the left, the archetypes of the selected category in the middle, a 3D preview of the selected prop on the right.

## Requirements
- PC version of GTA:V;
- 4 GB RAM (8+ recommended);
- Windows 7 and above, x64 processor;
- .NET Framework 4.8;
- DirectX 11 and Shader Model 4.0 capable graphics.

## Download
The [releases page](https://github.com/votekickAlex/CodeWalker/releases) carries the installers and portable builds for each version (2.0.8 when published):
- `PropViewer_2.0.2_x64-setup.exe` — NSIS installer (per-machine, default `S:\soft\PropViewer`, custom install folder can be chosen);
- `PropViewer_2.0.2_x64-portable.zip` — portable build without an installer.

Starting a new copy of the installed app closes the previous one automatically.

## Install and update
Run the NSIS setup and choose an install folder. If an installed copy is found, the setup offers to remove it first with a single checkbox "Delete settings when removing the old version" (unchecked by default, so settings are kept). It closes a running Prop Viewer, installs the new files and otherwise keeps `settings.json`, `error.log` and `output` intact. The finish page has two checkboxes, "Launch PropViewer" and "Create shortcut"; both are enabled by default, and Finish closes the setup. A Start Menu shortcut named `PropViewer` is always created. The uninstaller (Programs & Features or `uninstall.exe` in the install folder) has a checkbox to delete the application data as well. File associations are not registered. The default custom-content source `G:\Steam\steamapps\common\Grand Theft Auto V\mods\update\x64\dlcpacks` is pre-added; it can be removed in "Custom content...". When a newer release exists, the version in the header turns green. Clicking it asks for confirmation, downloads the setup with progress in the status line, installs it silently and starts the new version automatically.

Prop Viewer checks GitHub for a newer release at startup. When one is available, the version in the header (to the right of "by !votekickAlex") is highlighted; click it to download and run the new setup silently. If no setup asset is found, the releases page opens instead.

## Build
The `PropViewer` folder must sit in the repository root, next to the core library folder (`CodeWalker.Core`) and the main application folder (`CodeWalker`):
```
dotnet build -c Release PropViewer/PropViewer.csproj
```
or open `PropViewer.csproj` in Visual Studio and press Ctrl+Shift+B. The first build also compiles the main application project (the renderer lives there), so it takes longer. The compiled shaders are copied from the repository's `Shaders` folder next to the exe automatically. (`app.ico` must be in the `PropViewer` folder: it is the icon of the exe and is also shown in the header, it is built into the exe; `logo.png` is the original picture and is copied next to the exe.)

With NSIS 3.x installed, build both release artifacts in `installer/artifacts`:
```
installer/build-installer.ps1
```

## Run
```
PropViewer/bin/Release/net48/PropViewer.exe
```

## Usage
1. The GTA V folder is pre-filled (`G:/Steam/steamapps/common/Grand Theft Auto V`) and the game loads automatically (1-2 minutes). If the folder is wrong, fix it (Browse... or type a path) and press "Load game".
2. Click a category (ytyp): its archetypes appear in the middle list.
3. Click an archetype: the prop is shown in the preview, the details are shown under it.
   Favorites: the star button next to each list caption (or Ctrl+D) marks the selected item; favorites are shown first with a star (custom categories stay above the favorites). The star button under the caption filters the list to favorites only (in the archetype list: the favorite archetypes of all categories).
4. Both lists have a search box (name contains). The "All" button next to the archetype search switches it to all categories at once; every row then shows its category and the category is highlighted on selection.
5. Another game folder: type or pick it and press "Apply folder" (the tool restarts and loads it).
6. Custom props: "Custom content..." takes folders (with subfolders), dlc .rpf archives and loose .ytyp / .ydr / .yft / .ytd / .ydd files. They show up with the [custom] mark. A source can be switched off with its tick (without removing it); the tick is the only place that switches it, a click on the name just selects the row. The source added last is at the top. Custom ytyp are not hidden by the ytyp filters; models that no custom ytyp refers to are grouped by source. The list is remembered.

## View bar above the preview
A button that has a value other than the default one (Vertex colour, LOD) is highlighted like a switched on toggle.
- Wireframe (W) - triangle edges over the model (color 1D4C48)
- Collision (C) - collision of the prop when it is inside its model
- Skeleton (S) - bones of the model when it has a skeleton
- Bounds (B) - bounding box as black lines
- Vertex colour (V) - shows vertex colour 1 / 2 / 3 instead of the textures (press again to go on, then off)
- LOD (L) - level of detail that is shown
- Background - background color of the preview. The picker has a hex field (paste `#RRGGBB`), RGB / HSB numbers and 10 presets (the default background is 7DB2B2); the preview follows while you choose.
- HDR (H) - ON (default): the brightness adjusts itself to the scene, so the background color in the preview can differ from the chosen one. OFF: the background has exactly the chosen color.
- Views from one side (numpad only, like in Blender): Num 1 front, Ctrl+Num 1 back, Num 3 right, Ctrl+Num 3 left, Num 7 top, Ctrl+Num 7 bottom. Num 9 switches to the opposite of the current side view (front↔back, right↔left, top↔bottom). Num 5 toggles orthographic / perspective for props and interiors. Num 4 6 8 2 turn the view by 5 degrees and keep the current projection; a mouse drag turns the view and switches back to perspective.

## Render (P, button "Render" on the view bar)
Renders the selected prop into a png: P renders with the saved settings, Shift+P (or the "Render settings..." button) opens them: aspect ratio (1:1, 2:1, 1:2, 4:3, 3:2, 16:9, 21:9, 3:4, 2:3, 9:16 or custom), resolution (longer side: 16, 32, 64 ... 4096, powers of two like game textures; 512 by default), transparent background or the exact color of the Background button, HDR on / off, trimming of the empty edges, folder (default `H:\pictures\`). The prop is framed by its bounding box (and its geometry) so that its widest side touches the edge of the picture with 2 % free space (at least 3 pixels), from the current view direction. Files: `prop_render_front.png` (`_back`, `_left`, `_right`, `_top`, `_bottom` for the numpad views) or `prop_render_1.png`, `_2`, ... for a free view; existing files are never overwritten.
How it works: the prop is rendered on black and on white (without HDR), that gives the exact transparency of every pixel, also at the edges and for glass. With HDR the colors come from an HDR frame, so the background is exact in both cases.
Everything of this feature is in `RenderJob.cs`, `RenderComposer.cs`, `FrameReader.cs`, `SurfaceSizer.cs`, `RenderSettingsForm.cs` and the parts of `PreviewForm.cs` / `MainForm.cs` marked "[RENDER]" (to remove it: delete those files and parts).

Renders can be bigger than the screen: the 3D surface is resized on its own (`SurfaceSizer.cs`), the window keeps its size. In HDR mode the chosen background color is applied to the HDR buffer too (its brightness is still adjusted by the HDR exposure; the renders have the exact color). The buttons of the main window do not take the keyboard focus, so the arrow keys keep working in the lists. After Alt+Tab, or a click in the preview, the focus goes back to the list of props; Up / Down switch the props even when the focus is somewhere else (and always in full screen).

## Sets button
`Sets` (next to `Render settings...`) opens a small modeless window for the selected entry:
- for an `MLO` — a list of entity sets; ticking one adds its entities to the preview;
- for a `ydd` — a list of the drawables inside the dictionary; tick one to show that model in the preview (all are unticked by default). Entity sets are also unticked by default. Hold the left mouse button and move over the list to tick (or untick) several rows at once.
- for a ped — its components / drawables; all are ticked by default, unticking one hides it in the preview.

The button is enabled only for MLO and ydd entries.

## Hotkeys (F1 opens / closes the list in the program)
- F - full screen preview on / off
- Ctrl+F - focus on the prop (centers it and fits it into the view, the rotation stays)
- L - next LOD (High > Med > Low > VLow)
- R - reset the view (also the rotation)
- W - wireframe on / off
- C - collision on / off
- S - skeleton (bones) on / off
- B - bounding box on / off
- V - vertex colour: off > 1 > 2 > 3 (instead of textures)
- H - HDR on / off (off: the background has exactly the chosen color)
- P - render the prop into a png; Shift+P - render settings
- Ctrl+D - add / remove favorite (selected category or archetype)
- Ctrl+C - copy the name of the prop
- Ctrl+E - export the prop (opens the export window)
- Up / Down - switch props (also when the focus is elsewhere and in full screen)
- Shift+` - free camera on / off (Blender-style fly mode; left click leaves the camera where it is, Esc leaves and frames the prop again, then Esc leaves full screen)
- Esc - leave full screen
- F1 - hotkeys window on / off

The hotkeys are ignored while you type in a search box.

## Preview controls
- Shift+` - free camera: WASD move, Q/E down/up, mouse look, wheel changes speed by 0.1 per notch, Shift faster, Ctrl slower; left click leaves the camera at the current viewpoint, Esc leaves and re-frames the selected prop, `P` renders from the current free-camera viewpoint (e.g. inside an interior) without re-framing (the cursor is hidden while flying)
- left mouse drag - rotate the model
- mouse wheel - zoom (works over the preview whatever control has the focus)
- shift + left drag - move the view up / down / left / right (look at a part of the model closer)
- right mouse drag - move the light
- double click - reset the view ("Reset view" button does the same)
Every selected prop is framed automatically: the whole bounding box fits the view, a three-quarter angle is used, thin props (doors, signs) are shown face-on and flat ones (mats) from above.

## Details under the preview
For a normal prop the number of triangles is a traffic light: 2000 - 3999 green, 4000 - 9999 yellow, 10000 and more red. For an `MLO` the three lower cells show entities / rooms / portals; for a `YDD` they show the number of models. The details are shown below (size per axis: X / Y / Z, Z is up), along with an axes gizmo that shows how the model is turned in the view, and the buttons:
- Copy name - copies the archetype name
- Copy ytyp - copies the name of the ytyp (category) of the selected prop
- Copy ytd - copies the name of the texture dictionary of the selected prop
- Export prop... - exports the selected model (`.ydr`, `.yft` or `.ydd`) either as XML or as a valid standalone game resource file; the window has a format selector. Other options: export with textures (every texture of the model as .dds next to the file, in both formats), own folder per prop, open the folder when done. The choices are remembered.
- LOD: ... - switches the level of detail that is shown (High / Med / Low / VLow); the button shows the current one

## Filters
Toggle buttons above the lists. A lit button shows its group; an unlit button hides it. By default only `YTYP` is lit.

- `YTYP` - normal props of ordinary ytyp (drawable / fragment with a model file). Turn it off to inspect other groups separately.
- `Map` - categories named `*_strm` or `*_metadata*`, categories inside `*_metadata.rpf` archives, and prop names matching `*_lod` / `*_lod_*` / `*_slod*` (LOD models).
- `MLO` - interior definitions (normally dropped).
- `YDD` - drawable dictionaries (normally dropped).
- `Peds` - ped models, both game and custom (peds.ymt entries from custom content).
- `Models` - uninitialized / assetless archetypes and drawable or fragment archetypes whose model file is missing (normally dropped).
- `Unresolved` - prop names matching `0x*`.

`Models` entries are marked `[hidden]`; `MLO`, `YDD` and `Peds` entries are not; `MLO` entries carry an `[MLO]` label, and hovering over one explains the reason. Selecting an `MLO` entry renders all of its placed entities in the preview (the details show entity / room / portal counts); selecting a `YDD` renders the drawables enabled in the `Sets` window; other hidden entries without a model show a placeholder. Interiors can be rendered to PNG with `P` (the camera frames all placed entities); Export works for `YDD` as well. `Unresolved` entries are ordinary props with `0x*` names — they are not marked `[hidden]`. Duplicate ytyp, empty categories and ytyp that failed to load are still not shown. The number in brackets after a category name is the number of props left after the filters.

## Rules
- listed by default: props of type ydr (drawable) and yft (fragment) whose model file exists in the archives
- normally hidden (but available through the `MLO`, `YDD` and `Models` filters): interior definitions, drawable dictionaries, assetless / uninitialized archetypes and props whose model file is missing

The window starts maximized and cannot be made smaller than its view bar needs. The version is shown in the title and in the header. The result of every custom content scan is shown in the status line.
Settings (paths, key, filters) are stored in `settings.json` next to the exe. If something crashes, the details are written to `error.log` next to the exe.
