<div align="center">
    <h1>CodeWalker by dexyfex</h1>
    This program is for viewing the contents of GTAV RPF archives.
</div>

## Requirements:
- PC version of GTA:V;
- 4GB RAM (8+ recommended);
- Windows 7 and above, x64 processor;
- .NET framework 4.5 or newer from [Microsoft](https://www.microsoft.com/net/download/thank-you/net471);
- DirectX 11 and Shader Model 4.0 capable graphics.

# Prop Viewer:
Prop Viewer 1.9.9 by !votekickAlex - desktop tool. One window: categories (ytyp) on the left, the archetypes of the selected category in the middle, a 3D preview of the selected prop on the right.

A ready-to-run build is available on the [releases page](https://github.com/votekickAlex/CodeWalker/releases/tag/PropViewer-v1.9.9). Unzip it and run `PropViewer.exe`. The requirements are the same as for CodeWalker (GTA:V, .NET Framework 4.8, DirectX 11).

## Build
The `PropViewer` folder must sit in the repository root, next to the core library folder and the main application folder:
```
dotnet build -c Release PropViewer/PropViewer.csproj
```
or open `PropViewer.csproj` in Visual Studio and press Ctrl+Shift+B. The first build also compiles the main application project (the renderer lives there), so it takes longer. The compiled shaders are copied from the repository's `Shaders` folder next to the exe automatically. (`app.ico` must be in the `PropViewer` folder: it is the icon of the exe and is also shown in the header, it is built into the exe; `logo.png` is the original picture and is copied next to the exe.)

## Run
```
PropViewer/bin/Release/net48/PropViewer.exe
```
Starting a new copy closes the previous one automatically.

## Usage
1. The GTA V folder is pre-filled (`G:/Steam/steamapps/common/Grand Theft Auto V`) and the game loads automatically (1-2 minutes). If the folder is wrong, fix it (Browse... or type a path) and press "Load game".
2. Click a category (ytyp): its archetypes appear in the middle list.
3. Click an archetype: the prop is shown in the preview, the details are shown under it.
   Favorites: the star button next to each list caption (or Ctrl+D) marks the selected item; favorites are shown first with a star (custom categories stay above the favorites). The star button under the caption filters the list to favorites only (in the archetype list: the favorite archetypes of all categories).
4. Both lists have a search box (name contains). The "All" button next to the archetype search switches it to all categories at once; every row then shows its category and the category is highlighted on selection.
5. Another game folder: type or pick it and press "Apply folder" (the tool restarts and loads it).
6. Custom props: "Custom content..." takes folders (with subfolders), dlc .rpf archives and loose .ytyp / .ydr / .yft / .ytd files. They show up with the [custom] mark. A source can be switched off with its tick (without removing it); the tick is the only place that switches it, a click on the name just selects the row. The source added last is at the top. Custom ytyp are not hidden by the ytyp filters; models that no custom ytyp refers to are grouped by source. The list is remembered.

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
- Views from one side (numpad only, like in Blender): Num 1 front, Ctrl+Num 1 back, Num 3 right, Ctrl+Num 3 left, Num 7 top, Ctrl+Num 7 bottom. These views are orthographic; turning the view with the mouse or Num 4 6 8 2 (5 degrees per press) switches back to perspective.

## Render (P, button "Render" on the view bar)
Renders the selected prop into a png: P renders with the saved settings, Shift+P (or the "Render settings..." button) opens them: aspect ratio (1:1, 4:3, 3:2, 16:9, 21:9, 3:4, 2:3, 9:16 or custom), resolution (longer side: 16, 32, 64 ... 4096, powers of two like game textures; 512 by default), transparent background or the exact color of the Background button, HDR on / off, trimming of the empty edges, folder (default `H:\pictures\`). The prop is framed by its bounding box (and its geometry) so that its widest side touches the edge of the picture with 2 % free space (at least 3 pixels), from the current view direction. Files: `prop_render_front.png` (`_back`, `_left`, `_right`, `_top`, `_bottom` for the numpad views) or `prop_render_1.png`, `_2`, ... for a free view; existing files are never overwritten.
How it works: the prop is rendered on black and on white (without HDR), that gives the exact transparency of every pixel, also at the edges and for glass. With HDR the colors come from an HDR frame, so the background is exact in both cases.
Everything of this feature is in `RenderJob.cs`, `RenderComposer.cs`, `FrameReader.cs`, `SurfaceSizer.cs`, `RenderSettingsForm.cs` and the parts of `PreviewForm.cs` / `MainForm.cs` marked "[RENDER]" (to remove it: delete those files and parts).

Renders can be bigger than the screen: the 3D surface is resized on its own (`SurfaceSizer.cs`), the window keeps its size. In HDR mode the chosen background color is applied to the HDR buffer too (its brightness is still adjusted by the HDR exposure; the renders have the exact color). The buttons of the main window do not take the keyboard focus, so the arrow keys keep working in the lists. After Alt+Tab, or a click in the preview, the focus goes back to the list of props; Up / Down switch the props even when the focus is somewhere else (and always in full screen).

## Hotkeys (F1 shows them in the program)
F full screen preview on / off, Ctrl+F focus on the prop (centers it and fits it into the view, the rotation stays), R reset the view (also the rotation), Esc leave full screen, L next LOD, W wireframe on / off, Ctrl+C copy the name of the prop, Ctrl+E export the prop. Ctrl+D adds / removes the selected category or archetype from the favorites (the list with the focus decides). They are ignored while you type in a search box.

## Preview controls
- left mouse drag - rotate the model
- mouse wheel - zoom (works over the preview whatever control has the focus)
- shift + left drag - move the view up / down / left / right (look at a part of the model closer)
- right mouse drag - move the light
- double click - reset the view ("Reset view" button does the same)
Every selected prop is framed automatically: the whole bounding box fits the view, a three-quarter angle is used, thin props (doors, signs) are shown face-on and flat ones (mats) from above.

Under the preview (the number of triangles is a traffic light: 2000 - 3999 green, 4000 - 9999 yellow, 10000 and more red): details of the prop (size is shown per axis: X / Y / Z, Z is up), an axes gizmo that shows how the model is turned in the view, and the buttons:
- Copy name - copies the archetype name
- Copy ytyp - copies the name of the ytyp (category) of the selected prop
- Copy ytd - copies the name of the texture dictionary of the selected prop
- Export prop... - exports the selected prop as .ydr.xml / .yft.xml. The window asks for the folder and has options: export with textures (every texture of the prop as .dds next to the xml), own folder per prop, open the folder when done. The choices are remembered.
- LOD: ... - switches the level of detail that is shown (High / Med / Low / VLow); the button shows the current one

## Name filters (toggle buttons above the lists, same rules as in Props extractor)
- ytyp names: `*_strm` (streamed map sections), `*_metadata*` (map metadata) - on by default
- archives: `*_metadata.rpf` (every ytyp located in such an archive) - on by default
- prop names: `*_lod` / `*_slod*` (LOD models) - on by default, `0x*` (unresolved names) - off by default
A filter that is ON hides what it matches; switch it OFF to get those ytyp / props back. The number in brackets after a category name is the number of props left after the filters.

## Rules
- listed: props of type ydr (drawable) and yft (fragment) whose model file exists in the archives
- skipped: ydd (drawable dictionaries), interior definitions, assetless / uninitialized archetypes

The window starts maximized and cannot be made smaller than its view bar needs. The version is shown in the title and in the header. The result of every custom content scan is shown in the status line.
Settings (paths, key, filters) are stored in `settings.json` next to the exe. If something crashes, the details are written to `error.log` next to the exe.

# App Usage:
On first startup, the app will prompt to browse for the GTA:V game folder. If you have the Steam version installed
in the default location `(C:\Program Files (x86)\Steam\SteamApps\common\Grand Theft Auto V)`, then this step will be skipped automatically.

The World View will load by default. It will take a while to load. Use the WASD keys to move the camera. Hold shift to move faster. Drag the left mouse button to rotate the view. Use the mouse wheel to zoom in/out, and change the base movement speed. (Zoom in = slower motion) Xbox controller input is also supported. The Toolbox can be shown by clicking the `<<` button in the top right-hand corner of the screen. `T` opens the main toolbar.

First-person mode can be activated with the P key, or by pressing the Start button on the XBox controller. While in first-person mode, the left mouse button (or right trigger) will fire an egg.

Entities can be selected (with the right mouse button) by enabling the option on the Selection tab in the toolbox. The details of the selected entity, its archetype, and its drawable can be explored in the relevant sub-tabs. (This option can also be activated with the arrow button on the toolbar).

When an entity is selected, `E` will switch to edit mode (or alternatively, edit mode can be activated by switching the Widget mode to anything other than Default). When in edit mode, `Q` will exit edit mode, `W` toggles the position widget, E toggles rotation, and R toggles scale. Also when in edit mode, movement is still WSAD, but only while you're holding the left mouse button down, and not interacting with the widget. `Ctrl-Z` and `Ctrl-Y` will Undo and Redo entity transformation (position/rotation/scale) actions.

The Project Window allows a CodeWalker project to be created (`.cwproj`), and files added to it. Editing entities while the Project Window is open will add the entity's `.ymap` to the current project. `Ymap` files can then be saved to disk, for use in a map mod. New `ymap` files can also be created, and entities can be added and removed. Also supported for editing are `.ynd` files (traffic paths), trains `.dat files` (train tracks), and scenarios (`.ymt`). (A full tutorial on making map mods is out of the scope of this readme.)

A full explanation of all the tools in this application is still on the to-do list! The user is currently left to explore the options at their own peril. Note some options may cause CodeWalker to crash, or otherwise stop working properly. Restart the program if this happens! Also note that this program is a constant work in progress, so bugs and crashes are to be expected. Some parts of the world do not yet render correctly, but expect updates in the future to fix these issues.

# Menu Mode:
The app can also be started with a main menu instead of loading the world view. This can be useful for situations where the world
view is not needed, and the world loading can be avoided. To activate the menu mode, run CodeWalker with the 'menu' command line argument, e.g: CodeWalker.exe menu.

# Explorer Mode:
The app can be started with the `'explorer'` command line argument. This displays an interface much like OpenIV, with a Windows-Explorer style interface for browsing the game's .rpf archives. Double-click on files to open them. Viewers for most file types are available, but hex view will be shown as a fallback. To activate the explorer mode, run the command: CodeWalker.exe explorer. Alternatively, run the CodeWalker Explorer batch file in the program's directory.

# Main Toolbar:
The main toolbar is used to access most of the editing features in CodeWalker. Shortcuts for new, open and create files are provided. The selection mode can be changed with the "pointer" button. Move, rotate and scale buttons provide access to the different editing widget modes. Other shortcuts on the toolbar include buttons to open the Selection Info window, and the Project window. See the tooltips on the toolbar items for hints.

# Project Window:
The project window is the starting point for editing files in CodeWalker. Project files can be created, and files can be added to them. It is recommended to create and save a project file before adding files to be edited and saved. The tree view displays the files in the current project, and their contents.

# YMAP Editing:
New `YMAP` files can be created via the project window, and existing `YMAP` files can be edited. To edit an existing single player `YMAP`, first change codewalker DLC level to `patchday2ng`, and enable DLC. Open the toolbar, and enable Entity selection mode. Enable the Move widget with the toolbar Move button. Open the project window with the toolbar button. Changes made while the project window is open are automatically added to the project. Select an entity to edit by right clicking when the entity is moused over, and its bounding box shown in white. Move, rotate and/or scale the selected entity with the widget. When the first change is made, the entity's `YMAP` will be added to the current project. If no project is open, a new one will be created. The edited `YMAP` file can be saved to the drive using the File menu in the project window. After saving the file, it needs to be added into the mods folder. Using OpenIV, find the existing `YMAP` file using the search function (note: the correct path for the edited `YMAP` can be found in the selection info window in CodeWalker, when an entity is selected, look for `YMap`>`RpfFileEntry` in the selection info property grid). Replace the edited `YMAP` into a copy of the correct archive in the /mods folder. Newly created YMAPs can be added to DLC archives in the same manner.

# Train Tracks Editing:
[TODO - write this!]

# (YND) Traffic Paths Editing:
[TODO - write this!]

# (YMT) Scenario Regions Editing:
[TODO: write this!] <br>
See https://youtu.be/U0nrVL44Fb4 - Scenario Editing Tutorial

# Regarding game files: (FYI)

The PC GTAV world is stored in the `RPF` archives in many different file formats. As expected, some formats are used for storing rendering-related content, for example the textures and 3d models, while other formats are used for storing game and engine related data.

The main formats when it comes to rendering GTAV content are:
`.ytd` - Texture Dictionary - Stores texture data in a DirectX format convenient for loading to the GPU. 
`.ydr` - Drawable - Contains a single asset's 3d model. Can contain a Texture Dictionary, and up to 4 LODs of a model.
`.ydd` - Drawable Dictionary - A collection of Drawables packed into a single file.
`.yft` - Fragment - Contains a Drawable, along with other metadata for example physics data.

The content Assets are pieced together to create the GTAV world via MapTypes (Archetypes) and MapData (Entity placements). At a high level, Archetypes define objects that are placeable, and Entities define where those objects are placed to make up the world. The collision mesh data for the world is stored in Bounds files.

### The formats for these are:
`.ytyp` - MapTypes - Contains a group of MapTypes (Archetypes), each defining an object that could be placed.
`.ymap` - MapData - Contains placements of Archetypes, each defining an Entity in the world.
`.ybn` - Bounds - Contains collision mesh / bounding data for pieces of the world.

The EntityData contained within the MapData (`.ymap`) files forms the LOD hierarchy. This hierarchy is arranged such that the lowest detail version of the world, at the root of the hierarchy, is represented by a small number of large models that can all be rendered simultaneously to draw the world at a great distance. The next branch in the hierarchy splits each of these large models into a group of smaller objects, each represented in a higher detail than the previous level. This pattern is continued for up to 6 levels of detail. When rendering the world, the correct level of detail for each branch in the hierarchy needs to be determined, as obviously the highest detail objects cannot all be rendered at once due to limited computing resources.

In CodeWalker, This is done by recursing the LOD tree from the roots, checking how far away from the camera the node's Entity is. If it is below a certain value, then the current level is used, otherwise it moves to the next higher level, depending on the LOD distance setting. (In the Ymap view, the highest LOD, ORPHANHD, is not rendered by default. The ORPHANHD entities can often be manually rendered by specifying the correct `strm ymap` file for the area in question in the `ymap` text box. The `strm ymap` name can often be found by mouse-selecting a high detail object in the area and noting what `ymap` the entity is contained in, in the selection details panel.)