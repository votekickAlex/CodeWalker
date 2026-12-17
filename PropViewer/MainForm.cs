using CodeWalker.GameFiles;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Color = System.Drawing.Color;
using ContentAlignment = System.Drawing.ContentAlignment;
using Font = System.Drawing.Font;
using FontStyle = System.Drawing.FontStyle;
using Icon = System.Drawing.Icon;
using Point = System.Drawing.Point;
using Size = System.Drawing.Size;

namespace PropViewer
{
    internal class MainForm : Form, IMessageFilter
    {
        // ---------- look ----------
        static readonly Color ColBack = Color.FromArgb(30, 30, 34);
        static readonly Color ColPanel = Color.FromArgb(40, 40, 46);
        static readonly Color ColField = Color.FromArgb(24, 24, 28);
        static readonly Color ColText = Color.FromArgb(230, 230, 235);
        static readonly Color ColMuted = Color.FromArgb(150, 150, 160);
        static readonly Color ColAccent = Color.FromArgb(70, 130, 200);
        static readonly Color ColLine = Color.FromArgb(62, 62, 70);
        static readonly Color ColGold = Color.FromArgb(240, 200, 70);      // favorite stars
        // number of triangles as a traffic light: 2000 - 3999 green, 4000 - 9999 yellow, 10000 and more red, less: normal
        static readonly Color ColTrisGreen = Color.FromArgb(110, 220, 120);
        static readonly Color ColTrisYellow = Color.FromArgb(255, 210, 70);
        static readonly Color ColTrisRed = Color.FromArgb(255, 95, 95);

        static Color TrisColor(long tris)
        {
            if (tris >= 10000) return ColTrisRed;
            if (tris >= 4000) return ColTrisYellow;
            if (tris >= 2000) return ColTrisGreen;
            return Color.Empty;
        }
        static readonly Color ColBtn = Color.FromArgb(52, 52, 60);        // button, default state
        static readonly Color ColBtnOn = Color.FromArgb(45, 85, 135);     // button: on / not the default value

        const string SiteUrl = "https://votekickpanda.com/";
        const int WM_MOUSEWHEEL = 0x020A;

        // ---------- controls ----------
        Panel header;
        Label titleLabel;
        LinkLabel byLink;
        Label statusLabel;
        TextBox gtaBox;
        Button browseBtn, loadBtn;
        FlowLayoutPanel filterPanel;
        readonly Dictionary<string, CheckBox> filterBoxes = new Dictionary<string, CheckBox>();
        SplitContainer split1, split2;
        Label catCaption, propCaption;
        TextBox catSearch, propSearch;
        ListBox catList, propList;
        Panel previewHost;
        Label placeholder;
        Label liveLabel;
        Panel infoPanel;
        StatsPanel stats;
        ModelStats statsShown;
        int lodShown = -1;
        Button copyBtn, copyYtypBtn, copyYtdBtn, extractBtn, lodBtn, customBtn;
        CheckBox wireBtn, collisionBtn, skeletonBtn, boundsBtn, allBox, catFavOnly, propFavOnly;
        Button colourBtn;
        FlowLayoutPanel viewBar;
        Button bgBtn;
        CheckBox hdrBtn;
        Label versionLabel;
        Button renderBtn, renderSetBtn;                // [RENDER]
        Button setsBtn;
        SetsForm setsForm;
        bool renderBusy;
        RenderJob renderJob;
        System.Windows.Forms.Timer renderTimer;
        PictureBox logoBox;
        int previewMinWidth = 900;
        const float TopPitch = 1.55f;        // looking straight down / up (the camera does not go further)
        Button catFavBtn, propFavBtn;
        GizmoPanel gizmo;
        System.Windows.Forms.Timer gizmoTimer;
        ToolTip tips;
        System.Windows.Forms.Timer statusTimer;

        // ---------- state ----------
        PreviewForm preview;
        GameFileCache cache;
        List<Category> allCategories = new List<Category>();
        List<Category> gameCategories = new List<Category>();
        List<Category> customCategories = new List<Category>();
        string loadedFolder;
        List<Category> visibleCategories = new List<Category>();
        volatile bool loading;
        volatile string loadMessage = "";
        bool suppress;
        UpdateInfo updateInfo;
        bool updating;

        public MainForm()
        {
            Text = "Prop Viewer " + Program.Version;
            KeyPreview = true;              // free camera needs key up/down even when a list has the focus
            ClientSize = new Size(1500, 900);
            MinimumSize = new Size(1000, 620);
            StartPosition = FormStartPosition.CenterScreen;
            WindowState = FormWindowState.Maximized;
            BackColor = ColBack;
            ForeColor = ColText;
            Font = new Font("Segoe UI", 9.5f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            BuildUi();
            ApplyMinimumSize();

            Application.AddMessageFilter(this);
            // Leaving the app while the free camera is on would hide the cursor in other windows.
            Deactivate += (s, e) =>
            {
                if (preview == null || !preview.FlyMode) return;
                try { preview.ExitFly(); } catch { }
                flyKeys.Clear();
                SyncFlyInput();
            };
            // back from another window (Alt+Tab): the arrow keys must work in the list of props again
            Activated += (s, e) => { try { BeginInvoke(new Action(RestoreListFocus)); } catch { } };
            Shown += (s, e) =>
            {
                SetSplitters();
                if (Directory.Exists(Program.NormalizePath(gtaBox.Text))) StartLoad();
                else statusLabel.Text = "Set the GTA V folder and press Load game.";
                Updater.CheckAsync(info =>
                {
                    updateInfo = info;
                    if (info != null && info.Available)
                    {
                        versionLabel.ForeColor = Color.FromArgb(120, 220, 140);
                        versionLabel.Font = new Font(versionLabel.Font, FontStyle.Bold);
                        versionLabel.Cursor = Cursors.Hand;
                        tips.SetToolTip(versionLabel, "Update available: v" + info.Version + ". Click to download and install (the app restarts).");
                    }
                    else if (info != null && !string.IsNullOrEmpty(info.Error))
                    {
                        tips.SetToolTip(versionLabel, "Prop Viewer version " + Program.Version + " (update check failed: " + info.Error + ")");
                    }
                });
            };
        }

        // =====================================================================
        //  UI
        // =====================================================================

        void BuildUi()
        {
            tips = new ToolTip { InitialDelay = 400, ReshowDelay = 150, AutoPopDelay = 9000, ShowAlways = true };

            // ----- the three columns (added first: the Fill control goes below the docked bars) -----
            split1 = NewSplit();
            split2 = NewSplit();
            split1.Dock = DockStyle.Fill;
            split2.Dock = DockStyle.Fill;
            Controls.Add(split1);
            split1.SplitterMoved += (s, e) => UpdateMinimumSize();
            split2.SplitterMoved += (s, e) => UpdateMinimumSize();

            // categories
            BuildColumn(split1.Panel1, "Categories (ytyp)", out catCaption, out catFavBtn, out catFavOnly, out catSearch, out catList);
            // archetypes
            BuildColumn(split2.Panel1, "Archetypes", out propCaption, out propFavBtn, out propFavOnly, out propSearch, out propList);
            split1.Panel2.Controls.Add(split2);

            catSearch.TextChanged += (s, e) => FillCategoryList(SelectedCategoryName());
            catList.SelectedIndexChanged += (s, e) => { if (!suppress) FillPropList(); UpdateFavButtons(); };
            catFavBtn.Click += (s, e) => ToggleFavCategory();
            propFavBtn.Click += (s, e) => ToggleFavProp();
            catFavOnly.CheckedChanged += (s, e) => FillCategoryList(SelectedCategoryName());
            propFavOnly.CheckedChanged += (s, e) => FillPropList();
            propSearch.TextChanged += (s, e) => FillPropList();
            allBox = new NoFocusCheckBox
            {
                Appearance = Appearance.Button,
                Text = "All",
                Dock = DockStyle.Right,
                Width = 44,
                FlatStyle = FlatStyle.Flat,
                ForeColor = ColText,
                BackColor = ColField,
                TextAlign = ContentAlignment.MiddleCenter,
                Cursor = Cursors.Hand
            };
            allBox.FlatAppearance.BorderColor = ColLine;
            allBox.FlatAppearance.CheckedBackColor = Color.FromArgb(45, 85, 135);
            tips.SetToolTip(allBox, "ON: search the typed name in all categories at once");
            allBox.CheckedChanged += (s, e) => FillPropList();
            propSearch.Parent.Controls.Add(allBox);
            propList.SelectedIndexChanged += (s, e) => { if (!suppress) ShowSelected(); UpdateFavButtons(); };

            // ----- right side: preview + info -----
            previewHost = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(51, 102, 153) };
            placeholder = new Label
            {
                Dock = DockStyle.Fill,
                Text = "Load the game to see the props",
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = Color.FromArgb(210, 220, 235),
                BackColor = Color.FromArgb(38, 60, 88),
                Font = new Font("Segoe UI", 13f)
            };
            previewHost.Controls.Add(placeholder);

            liveLabel = new Label
            {
                Dock = DockStyle.Bottom,
                Height = 22,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = ColMuted,
                BackColor = ColPanel,
                Padding = new Padding(8, 0, 0, 0),
                Text = ""
            };

            infoPanel = new Panel { Dock = DockStyle.Bottom, Height = 128, BackColor = ColPanel };
            stats = new StatsPanel { Dock = DockStyle.Fill, BackColor = ColPanel };
            stats.SetCaptions(StatCaptions);
            gizmo = new GizmoPanel { Dock = DockStyle.Right, Width = 130, BackColor = ColPanel };

            var grid = new TableLayoutPanel
            {
                Dock = DockStyle.Right,
                Width = 290,
                Padding = new Padding(4, 8, 10, 8),
                ColumnCount = 2,
                RowCount = 2,
                BackColor = ColPanel
            };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            for (int i = 0; i < 2; i++) grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));

            copyBtn = NewButton("Copy name");
            copyYtypBtn = NewButton("Copy ytyp");
            copyYtdBtn = NewButton("Copy ytd");
            tips.SetToolTip(copyYtdBtn, "Copies the name of the texture dictionary (ytd) of the selected prop");
            extractBtn = NewButton("Export prop...");
            foreach (Control c in new Control[] { copyBtn, copyYtypBtn, copyYtdBtn, extractBtn })
            {
                c.Dock = DockStyle.Fill;
                c.Margin = new Padding(3);
            }
            copyBtn.Click += (s, e) => CopyName();
            copyYtypBtn.Click += (s, e) => CopyYtyp();
            copyYtdBtn.Click += (s, e) => CopyYtd();
            extractBtn.Click += (s, e) => ExportProp();
            grid.Controls.Add(copyBtn, 0, 0);
            grid.Controls.Add(copyYtypBtn, 1, 0);
            grid.Controls.Add(copyYtdBtn, 0, 1);
            grid.Controls.Add(extractBtn, 1, 1);

            // docked from the last added to the first: the grid ends at the right edge, the gizmo to its left
            infoPanel.Controls.Add(stats);
            infoPanel.Controls.Add(gizmo);
            infoPanel.Controls.Add(grid);
            SetButtonsEnabled(false);

            // ----- view bar above the preview: overlays, vertex colour, LOD, views from one side -----
            viewBar = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 38,
                BackColor = ColPanel,
                Padding = new Padding(6, 5, 6, 0),
                WrapContents = false,
                AutoScroll = false,
                Enabled = false
            };
            wireBtn = NewToggle("Wireframe");
            collisionBtn = NewToggle("Collision");
            skeletonBtn = NewToggle("Skeleton");
            boundsBtn = NewToggle("Bounds");
            wireBtn.CheckedChanged += (s, e) => { if (preview != null) preview.ShowWire = wireBtn.Checked; };
            collisionBtn.CheckedChanged += (s, e) => { if (preview != null) preview.ShowCollision = collisionBtn.Checked; };
            skeletonBtn.CheckedChanged += (s, e) => { if (preview != null) preview.ShowSkeleton = skeletonBtn.Checked; };
            boundsBtn.CheckedChanged += (s, e) => { if (preview != null) preview.ShowBounds = boundsBtn.Checked; };
            colourBtn = NewButton("Vertex colour: off");
            colourBtn.Margin = new Padding(8, 0, 5, 0);
            colourBtn.Click += (s, e) => { if (preview != null) preview.CycleColourMode(); };
            lodBtn = NewButton("LOD: -");
            lodBtn.Margin = new Padding(0, 0, 5, 0);
            lodBtn.Click += (s, e) => { if (preview != null) preview.CycleLod(); };
            lodBtn.Enabled = false;     // until a prop is selected

            bgBtn = NewButton("Background...");
            bgBtn.Margin = new Padding(0, 0, 5, 0);
            bgBtn.Click += (s, e) => ChooseBackground();
            hdrBtn = NewToggle("HDR");
            hdrBtn.Checked = Program.Settings.previewHdrOn;
            hdrBtn.CheckedChanged += (s, e) =>
            {
                Program.Settings.previewHdrOn = hdrBtn.Checked;
                Program.SaveSettings();
                if (preview != null) preview.UseHdr = hdrBtn.Checked;
            };

            viewBar.Controls.Add(wireBtn);
            viewBar.Controls.Add(collisionBtn);
            viewBar.Controls.Add(skeletonBtn);
            viewBar.Controls.Add(boundsBtn);
            viewBar.Controls.Add(colourBtn);
            viewBar.Controls.Add(lodBtn);
            viewBar.Controls.Add(bgBtn);
            viewBar.Controls.Add(hdrBtn);

            // [RENDER]
            renderBtn = NewButton("Render (P)");
            renderBtn.Margin = new Padding(14, 0, 5, 0);
            renderBtn.Click += (s, e) => DoRender();
            renderSetBtn = NewButton("Render settings...");
            renderSetBtn.Margin = new Padding(0, 0, 5, 0);
            renderSetBtn.Click += (s, e) => OpenRenderSettings();
            setsBtn = NewButton("Sets");
            setsBtn.Margin = new Padding(0, 0, 5, 0);
            setsBtn.Click += (s, e) => OpenSets();
            viewBar.Controls.Add(renderBtn);
            viewBar.Controls.Add(renderSetBtn);
            viewBar.Controls.Add(setsBtn);
            renderTimer = new System.Windows.Forms.Timer { Interval = 100 };
            renderTimer.Tick += (s, e) => CheckRender();
            // the buttons get a fixed width that fits their longest text
            FixWidth(wireBtn, "Wireframe");
            FixWidth(collisionBtn, "Collision");
            FixWidth(skeletonBtn, "Skeleton");
            FixWidth(boundsBtn, "Bounds");
            FixWidth(colourBtn, "Vertex colour: off", "Vertex colour 1", "Vertex colour 2", "Vertex colour 3");
            FixWidth(lodBtn, "LOD: High  (1/4)", "LOD: Med  (2/4)", "LOD: Low  (3/4)", "LOD: VLow  (4/4)");
            FixWidth(bgBtn, "Background...");
            FixWidth(hdrBtn, "HDR");
            FixWidth(renderBtn, "Render (P)");       // [RENDER]
            FixWidth(renderSetBtn, "Render settings...");
            FixWidth(setsBtn, "Sets");

            split2.Panel2.Controls.Add(previewHost);
            split2.Panel2.Controls.Add(liveLabel);
            split2.Panel2.Controls.Add(infoPanel);
            split2.Panel2.Controls.Add(viewBar);

            // ----- filters bar -----
            filterPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 46,
                BackColor = ColPanel,
                Padding = new Padding(8, 5, 8, 0),
                WrapContents = false,
                AutoScroll = false
            };
            filterPanel.Controls.Add(new Label
            {
                Text = "Filters:",
                AutoSize = true,
                ForeColor = ColMuted,
                Margin = new Padding(0, 6, 6, 0)
            });
            int filterWidth = Filters.All.Where(f => !f.noButton).Max(f => TextRenderer.MeasureText(f.label, Font).Width) + 40;
            foreach (var f in Filters.All)
            {
                if (f.noButton) continue;              // merged into another button
                var def = f;
                var cb = new NoFocusCheckBox
                {
                    Appearance = Appearance.Button,
                    Text = f.label,
                    AutoSize = false,
                    FlatStyle = FlatStyle.Flat,
                    ForeColor = ColText,
                    BackColor = ColField,
                    Margin = new Padding(0, 0, 4, 0),
                    Padding = new Padding(2, 1, 2, 1),
                    TextAlign = ContentAlignment.MiddleCenter,
                    Cursor = Cursors.Hand
                };
                cb.FlatAppearance.BorderSize = 1;
                cb.FlatAppearance.MouseOverBackColor = Color.FromArgb(62, 62, 70);
                // Uniform width for all filter buttons, based on the longest label.
                cb.Size = new Size(filterWidth, 32);
                cb.FlatAppearance.BorderColor = ColLine;
                cb.FlatAppearance.CheckedBackColor = Color.FromArgb(45, 85, 135);
                bool on;
                cb.Checked = Program.Settings.filters.TryGetValue(f.id, out on) ? on : f.defaultOn;
                cb.CheckedChanged += (s, e) =>
                {
                    Program.Settings.filters[def.id] = ((CheckBox)s).Checked;
                    Program.SaveSettings();
                    if (allCategories.Count > 0) RefreshCategories();
                };
                if (def.kind == "special")
                    tips.SetToolTip(cb, def.id == "show_mlo" ? "Show MLO interior definitions" :
                                        def.id == "show_ydd" ? "Show drawable dictionaries (ydd)" :
                                        def.id == "show_peds" ? "Show ped models (game and custom)" :
                                                               "Show archetypes without a model");
                else if (def.kind == "normal")
                    tips.SetToolTip(cb, "Show normal ytyp props (turn off to inspect LOD / YDD / MLO separately)");
                else if (def.id == "show_map")
                    tips.SetToolTip(cb, "ytyp names: *_strm and *_metadata*; archives: *_metadata.rpf; LOD models: *_lod / *_lod_* / *_slod*\nON = shown, OFF = hidden");
                else
                    tips.SetToolTip(cb, (def.kind == "prop" ? "Prop (archetype) names: " : def.target == "archive" ? "Archive names: " : "ytyp names: ") +
                                        def.pattern + "\nON = shown, OFF = hidden");
                filterBoxes[f.id] = cb;
                filterPanel.Controls.Add(cb);
            }
            Controls.Add(filterPanel);

            // ----- header -----
            header = new Panel { Dock = DockStyle.Top, Size = new Size(ClientSize.Width, 78), BackColor = ColBack };
            logoBox = new PictureBox
            {
                Location = new Point(12, 4),
                Size = new Size(48, 48),
                SizeMode = PictureBoxSizeMode.Zoom,
                Image = LoadLogo(48)
            };
            titleLabel = new Label
            {
                Text = "Prop Viewer",
                AutoSize = true,
                Font = new Font("Segoe UI", 16f, FontStyle.Bold),
                ForeColor = ColText,
                Location = new Point(62, 6)
            };
            byLink = new LinkLabel
            {
                Text = "by !votekickAlex",
                AutoSize = true,
                LinkColor = ColAccent,
                ActiveLinkColor = Color.FromArgb(120, 170, 230),
                VisitedLinkColor = ColAccent,
                Location = new Point(208, 16)
            };
            byLink.LinkClicked += (s, e) =>
            {
                try { Process.Start(SiteUrl); } catch { }
            };
            versionLabel = new Label
            {
                Text = "v" + Program.Version,
                AutoSize = true,
                ForeColor = ColMuted,
                Location = new Point(330, 17)
            };
            versionLabel.Click += (s, e) =>
            {
                if (updating || updateInfo == null || !updateInfo.Available) return;
                var answer = MessageBox.Show(this,
                    "Update Prop Viewer to v" + updateInfo.Version + "?\n\n" +
                    "The setup is downloaded in the background. The program will close during installation and start again automatically.",
                    "Update available", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
                if (answer != DialogResult.Yes) return;

                updating = true;
                versionLabel.Cursor = Cursors.Default;
                Action<string> report = msg =>
                {
                    try { BeginInvoke(new Action(() => statusLabel.Text = msg)); } catch { }
                };
                Updater.LaunchInstaller(updateInfo, report);
            };
            statusLabel = new Label
            {
                AutoEllipsis = true,
                ForeColor = ColMuted,
                Location = new Point(382, 16),
                Size = new Size(ClientSize.Width - 382 - 12, 20),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            var gtaLabel = new Label
            {
                Text = "GTA V folder",
                AutoSize = true,
                ForeColor = ColMuted,
                Location = new Point(14, 49)
            };
            gtaBox = new TextBox
            {
                Text = Program.Settings.gtaFolder,
                BackColor = ColField,
                ForeColor = ColText,
                BorderStyle = BorderStyle.FixedSingle,
                Location = new Point(100, 45),
                Size = new Size(ClientSize.Width - 100 - 410, 24),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            customBtn = NewButton("Custom content...");
            customBtn.Location = new Point(ClientSize.Width - 400, 44);
            customBtn.Size = new Size(150, 26);
            customBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            customBtn.Enabled = false;
            customBtn.Click += (s, e) => OpenCustom();
            tips.SetToolTip(customBtn, "Add folders, dlc .rpf archives or loose .ytyp / .ydr / .yft / .ytd / .ydd files with custom props");
            browseBtn = NewButton("Browse...");
            browseBtn.Location = new Point(ClientSize.Width - 240, 44);
            browseBtn.Size = new Size(100, 26);
            browseBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            browseBtn.Click += (s, e) =>
            {
                var picked = FolderPicker.Pick(Program.NormalizePath(gtaBox.Text), "Select the GTA V folder");
                if (!string.IsNullOrEmpty(picked)) gtaBox.Text = picked;
            };
            loadBtn = NewButton("Load game");
            loadBtn.Location = new Point(ClientSize.Width - 130, 44);
            loadBtn.Size = new Size(118, 26);
            loadBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            loadBtn.BackColor = Color.FromArgb(45, 85, 135);
            loadBtn.Click += (s, e) => { if (cache != null) ApplyFolder(); else StartLoad(); };
            header.Controls.AddRange(new Control[] { logoBox, titleLabel, byLink, versionLabel, statusLabel, gtaLabel, gtaBox, customBtn, browseBtn, loadBtn });
            statusLabel.TextChanged += (s, e) => tips.SetToolTip(statusLabel, statusLabel.Text);
            AddTooltips();
            Controls.Add(header);

            statusTimer = new System.Windows.Forms.Timer { Interval = 300 };
            statusTimer.Tick += (s, e) => UpdateLiveStatus();
            statusTimer.Start();

            gizmoTimer = new System.Windows.Forms.Timer { Interval = 40 };
            gizmoTimer.Tick += (s, e) => { try { gizmo.Poll(preview); } catch { } };
            gizmoTimer.Start();
        }

        // every control gets a tooltip; hotkeys are named in them
        void AddTooltips()
        {
            tips.SetToolTip(logoBox, "Prop Viewer");
            tips.SetToolTip(titleLabel, "Prop Viewer: browse the props of the game and of custom content");
            tips.SetToolTip(byLink, "Opens the website of !votekickAlex");
            tips.SetToolTip(gtaBox, "Folder with GTA5.exe. Pick another one and press the button on the right.");
            tips.SetToolTip(browseBtn, "Choose the GTA V folder");
            tips.SetToolTip(loadBtn, "Loads the game from the folder in the box");
            tips.SetToolTip(catSearch, "Search categories (ytyp) by name");
            tips.SetToolTip(propSearch, "Search archetypes by name (with the All button: in every category)");
            tips.SetToolTip(catList, CatListTip);
            tips.SetToolTip(propList, PropListTip);
            tips.SetToolTip(catFavBtn, "Add / remove the selected category from the favorites (Ctrl+D)");
            tips.SetToolTip(propFavBtn, "Add / remove the selected archetype from the favorites (Ctrl+D)");
            tips.SetToolTip(catFavOnly, "ON: show only favorite categories");
            tips.SetToolTip(propFavOnly, "ON: show the favorite archetypes of all categories");
            tips.SetToolTip(allBox, "ON: search the typed name in all categories at once");
            tips.SetToolTip(copyBtn, "Copies the archetype name (Ctrl+C)");
            tips.SetToolTip(copyYtypBtn, "Copies the name of the ytyp (category) of the selected prop");
            tips.SetToolTip(extractBtn, "Exports the selected prop (ydr/yft/ydd) as xml or as the original game file, with DDS textures if you want (Ctrl+E)");
            tips.SetToolTip(collisionBtn, "Shows the collision of the prop, if it has any inside its model (hotkey C)");
            tips.SetToolTip(skeletonBtn, "Shows the bones of the model, if it has a skeleton (hotkey S)");
            tips.SetToolTip(boundsBtn, "Shows the bounding box as black lines (hotkey B)");
            tips.SetToolTip(colourBtn, "Shows the vertex colours instead of the textures: off > colour 1 > 2 > 3 (hotkey V)");
            tips.SetToolTip(viewBar, "Overlays, vertex colours, level of detail, background, render and entity sets / ydd models");
            tips.SetToolTip(renderBtn, "Renders the selected prop into a png with the render settings (hotkey P)");     // [RENDER]
            tips.SetToolTip(renderSetBtn, "Aspect ratio, resolution, background, HDR, trimming and folder of the render (hotkey Shift+P)");
            tips.SetToolTip(setsBtn, "Entity sets of an MLO or models inside a ydd (enabled only for those entries)");
            tips.SetToolTip(bgBtn, "Background colour of the preview (a flat colour: easy to cut out of screenshots)");
            tips.SetToolTip(hdrBtn, "ON: HDR, the brightness adjusts itself to the scene and the background colour changes with it.\nOFF: the background has exactly the chosen colour. (hotkey H)");
            tips.SetToolTip(versionLabel, "Prop Viewer version " + Program.Version);
            tips.SetToolTip(lodBtn, "Switches the level of detail that is shown (hotkey L)");
            tips.SetToolTip(wireBtn, "Shows the triangle edges (wireframe) of the model on top of it (hotkey W)");
            tips.SetToolTip(gizmo, "Axes of the model as seen in the preview: X red, Y green, Z blue (Z is up)");
            tips.SetToolTip(liveLabel, "Loading state and renderer statistics. F1 shows the hotkeys.");
        }

        static SplitContainer NewSplit()
        {
            var sc = new SplitContainer
            {
                BackColor = ColLine,
                SplitterWidth = 5,
                FixedPanel = FixedPanel.Panel1
            };
            sc.Panel1.BackColor = ColPanel;
            sc.Panel2.BackColor = ColPanel;
            return sc;
        }

        void BuildColumn(Control host, string caption, out Label cap, out Button favBtn, out CheckBox favOnly, out TextBox search, out ListBox list)
        {
            list = new ListBox
            {
                Dock = DockStyle.Fill,
                BackColor = ColField,
                ForeColor = ColText,
                BorderStyle = BorderStyle.None,
                IntegralHeight = false,
                HorizontalScrollbar = false,
                Font = new Font("Segoe UI", 9.5f),
                DrawMode = DrawMode.OwnerDrawFixed
            };
            list.ItemHeight = list.Font.Height + 1;
            list.DrawItem += DrawListItem;
            list.MouseMove += ListMouseMove;
            list.MouseLeave += ListMouseLeave;
            search = new TextBox
            {
                Dock = DockStyle.Fill,
                BackColor = ColField,
                ForeColor = ColText,
                BorderStyle = BorderStyle.FixedSingle
            };
            favOnly = new NoFocusCheckBox
            {
                Appearance = Appearance.Button,
                Text = "\u2605",
                Dock = DockStyle.Right,
                Width = 34,
                FlatStyle = FlatStyle.Flat,
                ForeColor = Color.FromArgb(240, 200, 70),
                BackColor = ColField,
                TextAlign = ContentAlignment.MiddleCenter,
                Cursor = Cursors.Hand
            };
            favOnly.FlatAppearance.BorderColor = ColLine;
            favOnly.FlatAppearance.CheckedBackColor = Color.FromArgb(45, 85, 135);

            var searchWrap = new Panel { Dock = DockStyle.Top, Height = 34, Padding = new Padding(6, 4, 6, 4), BackColor = ColPanel };
            searchWrap.Controls.Add(search);
            searchWrap.Controls.Add(favOnly);

            cap = new Label
            {
                Dock = DockStyle.Fill,
                Text = caption,
                ForeColor = ColText,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(8, 0, 0, 0),
                BackColor = ColPanel
            };
            favBtn = new NoFocusButton
            {
                Dock = DockStyle.Right,
                Width = 34,
                Text = "\u2606",
                Font = new Font("Segoe UI", 11f),
                FlatStyle = FlatStyle.Flat,
                ForeColor = ColMuted,
                BackColor = ColPanel,
                Cursor = Cursors.Hand,
                UseVisualStyleBackColor = false,
                Enabled = false
            };
            favBtn.FlatAppearance.BorderSize = 0;
            var capPanel = new Panel { Dock = DockStyle.Top, Height = 28, BackColor = ColPanel };
            capPanel.Controls.Add(cap);
            capPanel.Controls.Add(favBtn);

            host.Controls.Add(list);
            host.Controls.Add(searchWrap);
            host.Controls.Add(capPanel);
        }

        // list rows: the star of a favorite is drawn in gold, the name in the normal text color
        void DrawListItem(object sender, DrawItemEventArgs e)
        {
            var lb = (ListBox)sender;
            e.DrawBackground();
            if (e.Index < 0 || e.Index >= lb.Items.Count) return;

            bool selected = (e.State & DrawItemState.Selected) != 0;
            var fore = selected ? System.Drawing.SystemColors.HighlightText : lb.ForeColor;
            var flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;

            string text = lb.Items[e.Index].ToString();
            int x = e.Bounds.X + 3;
            if (text.StartsWith("\u2605 ", StringComparison.Ordinal))
            {
                int sw = TextRenderer.MeasureText(e.Graphics, "\u2605", e.Font, new Size(int.MaxValue, int.MaxValue), flags).Width;
                TextRenderer.DrawText(e.Graphics, "\u2605", e.Font, new System.Drawing.Rectangle(x, e.Bounds.Y, sw + 2, e.Bounds.Height), ColGold, flags);
                x += sw + 5;
                text = text.Substring(2);
            }
            TextRenderer.DrawText(e.Graphics, text, e.Font, new System.Drawing.Rectangle(x, e.Bounds.Y, Math.Max(1, e.Bounds.Right - x), e.Bounds.Height), fore, flags);
            e.DrawFocusRectangle();
        }

        // a tooltip with the full name of the row under the mouse (long names are cut off in the lists)
        void ListMouseMove(object sender, MouseEventArgs e)
        {
            var lb = (ListBox)sender;
            int i = lb.IndexFromPoint(e.Location);
            int last = lb.Tag is int ? (int)lb.Tag : -2;
            if (i == last) return;
            lb.Tag = i;
            if (i >= 0 && i < lb.Items.Count)
            {
                var p = lb.Items[i] as PropItem;
                var text = lb.Items[i].ToString();
                if (p != null && p.HiddenKind != HiddenKind.None && p.HiddenKind != HiddenKind.Ped && p.HiddenKind != HiddenKind.Ydd && p.HiddenKind != HiddenKind.Mlo && !string.IsNullOrEmpty(p.HiddenReason))
                    text += "\nHidden: " + p.HiddenReason;
                tips.SetToolTip(lb, text);
            }
            else tips.SetToolTip(lb, ReferenceEquals(lb, catList) ? CatListTip : PropListTip);
        }

        void ListMouseLeave(object sender, EventArgs e)
        {
            ((ListBox)sender).Tag = null;
        }

        const string CatListTip = "Categories (ytyp). Click one to list its archetypes. Ctrl+D = favorite";
        const string PropListTip = "Archetypes of the category. Click one to preview it. Ctrl+D = favorite";

        static Button NewButton(string text)
        {
            var b = new NoFocusButton
            {
                Text = text,
                FlatStyle = FlatStyle.Flat,
                ForeColor = ColText,
                BackColor = Color.FromArgb(52, 52, 60),
                Height = 28,
                Cursor = Cursors.Hand,
                UseVisualStyleBackColor = false
            };
            b.FlatAppearance.BorderColor = ColLine;
            return b;
        }

        // the logo in the header is the application icon (app.ico, built into the exe); null when it is missing
        static System.Drawing.Image LoadLogo(int size)
        {
            try
            {
                var asm = System.Reflection.Assembly.GetExecutingAssembly();
                foreach (var name in asm.GetManifestResourceNames())
                {
                    if (!name.EndsWith("app.ico", StringComparison.OrdinalIgnoreCase)) continue;
                    using (var st = asm.GetManifestResourceStream(name))
                    using (var ico = new System.Drawing.Icon(st, new Size(size, size)))      // the size nearest to the wanted one is taken from the icon
                        return ico.ToBitmap();
                }
            }
            catch { }
            return null;
        }

        static CheckBox NewToggle(string text)
        {
            var c = new NoFocusCheckBox
            {
                Appearance = Appearance.Button,
                Text = text,
                FlatStyle = FlatStyle.Flat,
                ForeColor = ColText,
                BackColor = ColBtn,
                TextAlign = ContentAlignment.MiddleCenter,
                Margin = new Padding(0, 0, 5, 0),
                Padding = new Padding(4, 1, 4, 1),
                Cursor = Cursors.Hand
            };
            c.FlatAppearance.BorderColor = ColLine;
            c.FlatAppearance.CheckedBackColor = ColBtnOn;
            return c;
        }

        // fixed size that fits the longest of the texts the button can show
        void FixWidth(Control c, params string[] texts)
        {
            int w = 0;
            foreach (var t in texts) w = Math.Max(w, TextRenderer.MeasureText(t, Font).Width);
            c.AutoSize = false;
            c.Width = w + 30;
            c.Height = 26;
        }

        float sideHeading = 270.0f, sidePitch = 0.0f;

        void ViewTo(float heading, float pitch)
        {
            sideHeading = heading;
            sidePitch = pitch;
            if (preview != null) preview.SetView(heading, pitch);
        }

        // Numpad 9: switch to the opposite side of the current view (as in Blender).
        void ToggleSideView()
        {
            if (Math.Abs(sidePitch) > 1.0f) ViewTo(sideHeading, -sidePitch);   // top <-> bottom
            else ViewTo(sideHeading + 180.0f, sidePitch);                     // front/back, left/right
        }

        static Panel NewSpacer()
        {
            return new Panel { Dock = DockStyle.Top, Height = 6, BackColor = ColPanel };
        }

        // The window cannot get smaller than what the view bar above the preview needs
        void ApplyMinimumSize()
        {
            int barW = viewBar.Padding.Horizontal;
            foreach (Control c in viewBar.Controls) barW += c.Width + c.Margin.Horizontal;
            previewMinWidth = Math.Max(barW + 8, 960);
            UpdateMinimumSize(300, 360);
        }

        // minimum = left columns + splitters + the preview area; follows the splitters when they are moved
        void UpdateMinimumSize(int dist1, int dist2)
        {
            int chromeW = Width - ClientSize.Width;
            int chromeH = Height - ClientSize.Height;
            int w = dist1 + 5 + dist2 + 5 + previewMinWidth + chromeW;
            w = Math.Min(w, Screen.PrimaryScreen.WorkingArea.Width);      // never wider than the screen
            MinimumSize = new Size(w, 600 + chromeH);
            if (ClientSize.Width < w - chromeW) ClientSize = new Size(w - chromeW, ClientSize.Height);
        }

        void UpdateMinimumSize()
        {
            if (fullscreen || !IsHandleCreated || split1.Panel1Collapsed || split2.Panel1Collapsed) return;
            UpdateMinimumSize(split1.SplitterDistance, split2.SplitterDistance);
        }

        void SetSplitters()
        {
            try
            {
                // min sizes only after the form has its real size (a new SplitContainer is 150 px wide)
                split1.Panel1MinSize = 170;
                split1.Panel2MinSize = 170 + 5 + previewMinWidth;
                split2.Panel1MinSize = 170;
                split2.Panel2MinSize = previewMinWidth;
                split1.SplitterDistance = 300;
                split2.SplitterDistance = 360;
                UpdateMinimumSize();
            }
            catch { }
        }

        void SetButtonsEnabled(bool on)
        {
            if (setsBtn != null) setsBtn.Enabled = false;   // enabled per selection in ShowSelected
            copyBtn.Enabled = on;
            copyYtypBtn.Enabled = on;
            copyYtdBtn.Enabled = on;
            extractBtn.Enabled = on;
            if (lodBtn != null) lodBtn.Enabled = on;
        }

        // =====================================================================
        //  Loading the game
        // =====================================================================

        void StartLoad()
        {
            if (loading || cache != null) return;
            var folder = Program.NormalizePath(gtaBox.Text);
            gtaBox.Text = folder;
            if (!Directory.Exists(folder))
            {
                statusLabel.Text = "Folder not found: " + folder;
                return;
            }

            loading = true;
            loadMessage = "Starting...";
            loadBtn.Enabled = false;
            browseBtn.Enabled = false;
            gtaBox.Enabled = false;
            Program.Settings.gtaFolder = folder;
            Program.SaveSettings();

            new Thread(() => LoadGame(folder)) { IsBackground = true }.Start();
        }

        void LoadGame(string folder)
        {
            try
            {
                var sw = Stopwatch.StartNew();
                var settings = Program.Settings;

                bool gen9 = File.Exists(Path.Combine(folder, "gta5_enhanced.exe"));
                if (!gen9 && !File.Exists(Path.Combine(folder, "GTA5.exe")))
                    throw new Exception("GTA5.exe (or gta5_enhanced.exe) not found in: " + folder);

                loadMessage = "Reading keys from the game exe...";
                var tag = folder.ToLowerInvariant() + (gen9 ? "|enhanced" : "|legacy");
                string key = (settings.aesKeyTag == tag && !string.IsNullOrEmpty(settings.aesKey)) ? settings.aesKey : null;
                try
                {
                    GTA5Keys.LoadFromPath(folder, gen9, key);
                }
                catch
                {
                    if (string.IsNullOrEmpty(key)) throw;
                    GTA5Keys.LoadFromPath(folder, gen9, null);   // the saved key did not work - search again
                }
                if (GTA5Keys.PC_AES_KEY != null)
                {
                    settings.aesKey = Convert.ToBase64String(GTA5Keys.PC_AES_KEY);
                    settings.aesKeyTag = tag;
                    Program.SaveSettings();
                }

                var c = new GameFileCache(2147483648L, 10, folder, gen9, settings.dlc ?? "", false, "Installers;_CommonRedist");
                // Without this only the base game is indexed and every DLC prop is missing.
                c.EnableDlc = true;
                c.Init(s => { loadMessage = s; }, e => { });

                loadMessage = "Building the prop list...";
                var cats = Library.Build(c);

                var custom = new List<Category>();
                var enabledPaths = Program.EnabledCustomPaths();
                if (enabledPaths.Count > 0)
                {
                    loadMessage = "Scanning custom content...";
                    try { custom = Library.BuildCustom(c, enabledPaths, s => { loadMessage = s; }); }
                    catch { }
                }

                var secs = Math.Round(sw.Elapsed.TotalSeconds, 1).ToString(CultureInfo.InvariantCulture);
                Post(() => OnGameLoaded(c, cats, custom, secs));
            }
            catch (Exception ex)
            {
                var msg = ex.Message;
                Post(() => OnLoadFailed(msg));
            }
        }

        void Post(Action a)
        {
            try
            {
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke(a);
            }
            catch { }
        }

        void OnLoadFailed(string msg)
        {
            loading = false;
            statusLabel.Text = "Error: " + msg;
            loadBtn.Enabled = true;
            browseBtn.Enabled = true;
            gtaBox.Enabled = true;
        }

        void OnGameLoaded(GameFileCache c, List<Category> cats, List<Category> custom, string secs)
        {
            cache = c;
            gameCategories = cats;
            customCategories = custom;
            allCategories = custom.Concat(cats).ToList();
            loadedFolder = Program.NormalizePath(gtaBox.Text);
            loading = false;

            // another game folder can be chosen later: the tool restarts to load it
            loadBtn.Text = "Apply folder";
            loadBtn.Enabled = true;
            browseBtn.Enabled = true;
            gtaBox.Enabled = true;
            customBtn.Enabled = true;
            tips.SetToolTip(loadBtn, "Loads the game folder from the box (the tool restarts)");
            viewBar.Enabled = true;

            preview = new PreviewForm(cache);
            preview.MouseDown += (s, e) => propList.Focus();      // a click in the preview must not take the arrow keys away from the list
            var bg = GetBackground();
            preview.SetBackground(bg.R, bg.G, bg.B);
            preview.UseHdr = Program.Settings.previewHdrOn;
            previewHost.BackColor = bg;
            previewHost.Controls.Add(preview);
            placeholder.Visible = false;
            preview.Show();
            preview.BringToFront();
            if (!preview.StartRenderer())
            {
                MessageBox.Show("Unable to start the 3D preview (DirectX 11 is required).", "Prop Viewer", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }

            RefreshCategories();
            int props = allCategories.Sum(x => x.Props.Count);
            statusLabel.Text = "Game loaded in " + secs + " s: " + allCategories.Count + " categories, " + props + " props." +
                               (string.IsNullOrEmpty(Library.LastReport) ? "" : "  " + Library.LastReport);
            catList.Focus();
        }

        void UpdateLiveStatus()
        {
            try
            {
                if (loading)
                {
                    statusLabel.Text = loadMessage;
                    return;
                }
                if (preview != null)
                {
                    var s = preview.StatusText;
                    var r = preview.RendererStatus;
                    var fly = preview.FlyMode
                        ? "Camera speed: " + preview.FlySpeed.ToString("0.0", CultureInfo.InvariantCulture) + "     "
                        : "";
                    liveLabel.Text = fly + (preview.IsOrtho ? "Orthographic     " : "") + (string.IsNullOrEmpty(s) ? r : s + "     " + r);

                    var st = preview.Stats;
                    int lodNow = preview.CurrentLod;
                    if (st != null && ReferenceEquals(st.Item, propList.SelectedItem) && (!ReferenceEquals(st, statsShown) || lodNow != lodShown))
                    {
                        statsShown = st;
                        lodShown = lodNow;
                        stats.SetValue(8, FormatTris(st, lodNow));
                        stats.SetValueColor(8, TrisColor(st.Tris[lodNow]));
                        stats.SetValue(9, st.Verts[lodNow].ToString("N0", CultureInfo.InvariantCulture));
                        stats.SetValue(10, st.Geoms[lodNow].ToString(CultureInfo.InvariantCulture));
                    }
                    var sel = propList.SelectedItem as PropItem;
                    if (sel != null && sel.HiddenKind == HiddenKind.Ped)
                    {
                        if (setsBtn != null && !setsBtn.Enabled && preview.PedEnabled != null && preview.PedEnabled.Length > 0)
                            setsBtn.Enabled = true;
                        long t, v; int g; string ytd;
                        preview.GetPedStats(out t, out v, out g, out ytd);
                        var ci = CultureInfo.InvariantCulture;
                        stats.SetValue(4, string.IsNullOrEmpty(ytd) ? "-" : ytd);
                        stats.SetValue(7, preview.PedEnabled != null ? preview.PedEnabled.Count(x => x).ToString(ci) : "-");
                        stats.SetValue(8, t.ToString("N0", ci));
                        stats.SetValue(9, v.ToString("N0", ci));
                        stats.SetValue(10, g.ToString(ci));
                    }
                    lodBtn.Text = preview.LodText;
                    colourBtn.Text = preview.ColourText;
                    colourBtn.BackColor = preview.ColourMode != 0 ? ColBtnOn : ColBtn;     // not the default: highlighted
                    lodBtn.BackColor = preview.LodChanged ? ColBtnOn : ColBtn;
                }
            }
            catch { }
        }

        Color GetBackground()
        {
            try { return System.Drawing.ColorTranslator.FromHtml(Program.Settings.previewBgColor); }
            catch { return Color.FromArgb(125, 178, 178); }
        }

        // presets of the color picker
        static readonly string[] BgPresets =
        {
            "00B140", "67B346", "62A044", "7DB2B2", "B5EAD7", "B5EAD7", "150DF7", "2D7495", "C5C1C1", "2C3947"
        };

        void ApplyBackground(Color c)
        {
            if (preview != null) preview.SetBackground(c.R, c.G, c.B);
            previewHost.BackColor = c;
        }

        void ChooseBackground()
        {
            var old = GetBackground();
            using (var dlg = new ColorPickerForm(old, BgPresets, c => ApplyBackground(c)))     // the preview follows while you choose
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    var c = dlg.SelectedColor;
                    Program.Settings.previewBgColor = "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
                    Program.SaveSettings();
                    ApplyBackground(c);
                }
                else ApplyBackground(old);
            }
        }

        // ====================================================================
        //  [RENDER] render of the selected prop into a png (see RenderJob.cs)
        // ====================================================================

        void OpenSets()
        {
            var p = propList.SelectedItem as PropItem;
            if (preview == null || p == null) return;
            if (setsForm != null && !setsForm.IsDisposed)
            {
                setsForm.BringToFront();
                return;
            }

            if (p.HiddenKind == HiddenKind.Mlo && p.Arch is MloArchetype mlo)
            {
                var names = new List<string>();
                var sets = new List<MCMloEntitySet>();
                if (mlo.entitySets != null)
                    foreach (var set in mlo.entitySets)
                    {
                        if (set == null) continue;
                        set.ForceVisible = false;       // all sets start hidden
                        sets.Add(set);
                        names.Add(Library.HashName(set._Data.name) + "  (" + (set.Entities != null ? set.Entities.Length : 0) + " entities)");
                    }
                setsForm = new SetsForm("MLO entity sets - " + p.Name, names, null, (i, on) =>
                {
                    if (i < 0 || i >= sets.Count) return;
                    sets[i].ForceVisible = on;
                    preview.RefreshSets();
                });
            }
            else if (p.HiddenKind == HiddenKind.Ydd)
            {
                var names = preview.EnsureYdd(p);
                if (names == null || names.Count == 0)
                {
                    MessageBox.Show(this, "No drawables found in this ydd.", "Sets", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                var enabled = preview.YddEnabled;
                if (enabled != null)
                    for (int i = 0; i < enabled.Length; i++) enabled[i] = false;   // all models start hidden
                setsForm = new SetsForm("YDD models - " + p.Name, names, null, (i, on) => preview.SetYddEnabled(i, on));
            }
            else if (p.HiddenKind == HiddenKind.Ped && preview != null)
            {
                var names = preview.EnsurePed(p, true);
                if (names == null || names.Count == 0)
                {
                    MessageBox.Show(this, "No drawables found for this ped.", "Sets", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                setsForm = new SetsForm("Ped components - " + p.Name, names, preview.PedEnabled,
                                        (i, on) => preview.SetPedEnabled(i, on));
            }
            else
            {
                MessageBox.Show(this, "Sets are available for MLO and ydd entries.", "Sets", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            setsForm.FormClosed += (s, e) => { setsForm = null; };
            setsForm.Show(this);
        }

        void OpenRenderSettings()
        {
            if (renderBusy) return;
            var st = Program.Settings;
            using (var dlg = new RenderSettingsForm(st, GetBackground()))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                st.renderAspect = dlg.Aspect;
                st.renderCustomW = dlg.CustomW;
                st.renderCustomH = dlg.CustomH;
                st.renderSide = dlg.LongSide;
                st.renderTransparent = dlg.Transparent;
                st.renderHdr = dlg.Hdr;
                st.renderTrim = dlg.Trim;
                st.renderFolder = dlg.Folder;
                Program.SaveSettings();

                int w, h;
                RenderSettingsForm.ImageSize(st.renderAspect, st.renderCustomW, st.renderCustomH, st.renderSide, out w, out h);
                statusLabel.Text = "Render settings saved: " + w + " x " + h + " px, " + (st.renderTransparent ? "transparent" : "with background") +
                                   ", HDR " + (st.renderHdr ? "on" : "off") + ". Press P to render.";
            }
        }

        void DoRender()
        {
            if (renderBusy || preview == null || cache == null) return;
            var p = propList.SelectedItem as PropItem;
            if (p == null)
            {
                statusLabel.Text = "Select a prop to render first.";
                return;
            }

            var st = Program.Settings;
            int w, h;
            RenderSettingsForm.ImageSize(st.renderAspect, st.renderCustomW, st.renderCustomH, st.renderSide, out w, out h);

            var folder = string.IsNullOrWhiteSpace(st.renderFolder) ? @"H:\pictures\" : st.renderFolder;
            try { System.IO.Directory.CreateDirectory(folder); }
            catch (Exception ex)
            {
                MessageBox.Show(this, "The render folder cannot be used:\n" + ex.Message + "\n\nChange it in the render settings (Shift+P).", "Render", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var job = new RenderJob
            {
                W = w,
                H = h,
                Hdr = st.renderHdr,
                Transparent = st.renderTransparent,
                Trim = st.renderTrim,
                Background = GetBackground(),
                Folder = folder,
                PropName = p.Name,
                ViewName = preview.ViewName
            };
            renderJob = job;
            renderBusy = true;
            viewBar.Enabled = false;
            Cursor = Cursors.WaitCursor;
            statusLabel.Text = "Rendering " + p.Name + " (" + w + " x " + h + ")...";
            try
            {
                preview.BeginCapture(job);
                job.Add("requested " + w + " x " + h + ", 3D surface now " + preview.SurfaceText);
            }
            catch (Exception ex)
            {
                job.Add("exception: " + ex);
                try { preview.EndCapture(); } catch { }
                EndRender("Render failed: the 3D surface could not be resized to " + w + " x " + h + " (" + ex.Message + ")");
                return;
            }
            renderTimer.Start();
        }

        // the render thread has finished (or failed): back to the normal size, then compose and save in the background
        void CheckRender()
        {
            var job = renderJob;
            if (job == null || !job.Done) return;
            renderTimer.Stop();
            preview.EndCapture();

            if (job.Error != null)
            {
                EndRender("Render failed: " + job.Error);
                return;
            }

            statusLabel.Text = "Saving the picture...";
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string msg;
                try
                {
                    int ow, oh;
                    var path = RenderComposer.Save(job, out ow, out oh);
                    msg = "Rendered: " + path + "   (" + ow + " x " + oh + ")";
                }
                catch (Exception ex) { msg = "Render failed: " + ex.Message; }
                job.Frames = null;
                Post(() => EndRender(msg));
            });
        }

        void EndRender(string message)
        {
            statusLabel.Text = message;
            renderJob = null;
            renderBusy = false;
            viewBar.Enabled = true;
            Cursor = Cursors.Default;
        }

        void ApplyFolder()
        {
            var folder = Program.NormalizePath(gtaBox.Text);
            if (string.Equals(folder, loadedFolder, StringComparison.OrdinalIgnoreCase))
            {
                statusLabel.Text = "This folder is already loaded. Type or pick another folder first.";
                return;
            }
            if (!Directory.Exists(folder))
            {
                statusLabel.Text = "Folder not found: " + folder;
                return;
            }

            Program.Settings.gtaFolder = folder;
            Program.SaveSettings();
            try { Process.Start(Application.ExecutablePath); }     // the new copy closes this one and loads the new folder
            catch (Exception ex) { statusLabel.Text = "Could not restart: " + ex.Message; return; }
            Close();
        }

        void OpenCustom()
        {
            if (cache == null || loading) return;
            using (var dlg = new CustomForm(Program.Settings.customPaths, Program.Settings.customDisabled))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                Program.Settings.customPaths = dlg.Paths;
                Program.Settings.customDisabled = dlg.Disabled;
                Program.Settings.customPathsSet = true;
                Program.SaveSettings();
            }

            var paths = Program.EnabledCustomPaths();
            loading = true;
            loadMessage = "Scanning custom content...";
            customBtn.Enabled = false;
            var c = cache;
            new Thread(() =>
            {
                List<Category> custom;
                try { custom = Library.BuildCustom(c, paths, s => { loadMessage = s; }); }
                catch { custom = new List<Category>(); }
                Post(() =>
                {
                    customCategories = custom;
                    allCategories = customCategories.Concat(gameCategories).ToList();
                    loading = false;
                    customBtn.Enabled = true;
                    RefreshCategories();
                    statusLabel.Text = Library.LastReport;
                });
            }) { IsBackground = true }.Start();
        }

        // =====================================================================
        //  Lists
        // =====================================================================

        string SelectedCategoryName()
        {
            var c = catList.SelectedItem as Category;
            return c != null ? c.Name : null;
        }

        void RefreshCategories()
        {
            visibleCategories = Library.Apply(allCategories, Program.Settings.filters);
            FillCategoryList(SelectedCategoryName());
        }

        void FillCategoryList(string keepName)
        {
            var text = catSearch.Text.Trim();
            bool favOnly = catFavOnly.Checked;
            var items = visibleCategories
                .Where(c => (text.Length == 0 || c.Name.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0) && (!favOnly || Favorites.IsCat(c)))
                .OrderByDescending(c => c.Custom)                // custom content first,
                .ThenByDescending(c => Favorites.IsCat(c))      // then favorites (stable: the rest keeps its order)
                .Cast<object>().ToArray();

            suppress = true;
            catList.BeginUpdate();
            try
            {
                catList.Items.Clear();
                catList.Items.AddRange(items);
                if (keepName != null)
                {
                    for (int i = 0; i < catList.Items.Count; i++)
                    {
                        if (string.Equals(((Category)catList.Items[i]).Name, keepName, StringComparison.OrdinalIgnoreCase))
                        {
                            catList.SelectedIndex = i;
                            break;
                        }
                    }
                }
            }
            finally
            {
                catList.EndUpdate();
                suppress = false;
            }

            catCaption.Text = (favOnly ? "Favorite categories: " : "Categories (ytyp): ") + items.Length;
            FillPropList();
            UpdateFavButtons();
        }

        const int MaxSearchResults = 3000;

        // the archetype list shows every category at once: for the "All" search and for favorite archetypes
        bool IsGlobalMode()
        {
            return propFavOnly.Checked || (allBox != null && allBox.Checked && propSearch.Text.Trim().Length > 0);
        }

        void FillPropList()
        {
            var cat = catList.SelectedItem as Category;
            var keep = propList.SelectedItem as PropItem;
            var text = propSearch.Text.Trim();
            bool favOnly = propFavOnly.Checked;
            bool global = IsGlobalMode();

            IEnumerable<PropItem> source;
            if (global)
            {
                // search in every category that is left after the filters
                source = visibleCategories.SelectMany(c => c.Shown);
            }
            else
            {
                source = cat != null ? cat.Shown : (IEnumerable<PropItem>)new PropItem[0];
            }

            var items = source
                .Where(p => (text.Length == 0 || p.Name.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0) && (!favOnly || Favorites.IsProp(p)))
                .OrderByDescending(p => Favorites.IsProp(p))      // favorites first
                .Take(MaxSearchResults)
                .Cast<object>().ToArray();

            PropItem.ShowYtyp = global;     // in the all-categories mode every row also tells its category

            suppress = true;
            propList.BeginUpdate();
            try
            {
                propList.Items.Clear();
                propList.Items.AddRange(items);
                if (keep != null)
                {
                    int idx = Array.IndexOf(items, keep);
                    if (idx >= 0) propList.SelectedIndex = idx;
                }
            }
            finally
            {
                propList.EndUpdate();
                suppress = false;
            }

            string more = items.Length >= MaxSearchResults ? "+" : "";
            if (favOnly) propCaption.Text = "Favorite archetypes: " + items.Length + more;
            else if (global) propCaption.Text = "Archetypes in all categories: " + items.Length + more;
            else propCaption.Text = cat != null ? "Archetypes: " + items.Length : "Archetypes";

            if (propList.SelectedItem == null)
            {
                stats.Clear();
                SetButtonsEnabled(false);
            }
            UpdateFavButtons();
        }

        // star buttons next to the list captions: filled when the selected item is a favorite
        void UpdateFavButtons()
        {
            var c = catList.SelectedItem as Category;
            var p = propList.SelectedItem as PropItem;
            SetStar(catFavBtn, c != null, Favorites.IsCat(c));
            SetStar(propFavBtn, p != null, Favorites.IsProp(p));
        }

        static void SetStar(Button b, bool enabled, bool fav)
        {
            b.Enabled = enabled;
            b.Text = fav ? "\u2605" : "\u2606";
            b.ForeColor = fav ? ColGold : ColMuted;
        }

        void ToggleFavCategory()
        {
            var c = catList.SelectedItem as Category;
            if (c == null) return;
            Favorites.ToggleCat(c);
            FillCategoryList(c.Name);
        }

        void ToggleFavProp()
        {
            var p = propList.SelectedItem as PropItem;
            if (p == null) return;
            Favorites.ToggleProp(p);
            FillPropList();
        }

        void ShowSelected()
        {
            if (setsForm != null && !setsForm.IsDisposed) setsForm.Close();
            var p = propList.SelectedItem as PropItem;
            if (p == null)
            {
                SetButtonsEnabled(false);
                stats.Clear();
                return;
            }

            bool hidden = p.HiddenKind != HiddenKind.None;
            bool mlo = hidden && p.HiddenKind == HiddenKind.Mlo && p.Arch is MloArchetype;
            bool ydd = hidden && p.HiddenKind == HiddenKind.Ydd;
            bool pedModel = hidden && p.HiddenKind == HiddenKind.Ped;
            List<string> yddNames = null;
            bool hasSets = false;
            if (mlo)
            {
                var ma = (MloArchetype)p.Arch;
                hasSets = ma.entitySets != null && ma.entitySets.Any(s => s != null && s.Entities != null && s.Entities.Length > 0);
            }
            else if (ydd && preview != null)
            {
                yddNames = preview.EnsureYdd(p);
                hasSets = yddNames != null && yddNames.Count > 1;
            }
            else if (pedModel && preview != null)
            {
                hasSets = false;   // the render thread loads the ped; Sets is enabled later if there are drawables
            }
            SetButtonsEnabled(true);                     // Copy name / ytyp / ytd work for any archetype
            if (setsBtn != null) setsBtn.Enabled = hasSets;
            if (hidden)
            {
                extractBtn.Enabled = ydd;               // a ydd is one file and can be exported too
                if (lodBtn != null) lodBtn.Enabled = false;
            }
            if (hidden && !mlo && !ydd && !pedModel)
            {
                placeholder.Text = "No model to preview: " + (p.HiddenReason ?? "hidden archetype");
                placeholder.Visible = true;
                if (preview != null) preview.Visible = false;
                if (viewBar != null) viewBar.Enabled = false;
            }
            else
            {
                placeholder.Visible = false;
                if (preview != null) { preview.Visible = true; preview.ShowProp(p); }
                if (viewBar != null && preview != null) viewBar.Enabled = true;
            }
            statsShown = null;
            lodShown = -1;
            stats.SetCaptions(pedModel ? PedStatCaptions : mlo ? MloStatCaptions : StatCaptions);

            if (copyYtdBtn != null)
            {
                copyYtdBtn.Text = mlo ? "Copy ytyp XML" : "Copy ytd";
                tips.SetToolTip(copyYtdBtn, mlo
                    ? "Copies the full XML of the ytyp that contains this MLO"
                    : "Copies the name of the texture dictionary of the selected prop");
            }
            if (pedModel)
            {
                var v = new string[PedStatCaptions.Length];
                long tris = 0, verts = 0;
                int geoms = 0;
                string ytd = "";
                if (preview != null) preview.GetPedStats(out tris, out verts, out geoms, out ytd);
                var ci = CultureInfo.InvariantCulture;
                v[0] = p.Name;
                v[1] = "ped model";
                v[2] = "peds.ymt";                       // peds are not in a ytyp, they come from peds.ymt
                v[3] = p.Source ?? "-";
                v[4] = string.IsNullOrEmpty(ytd) ? "-" : ytd;
                v[5] = "-";
                v[6] = "-";
                v[7] = (preview != null && preview.PedEnabled != null) ? preview.PedEnabled.Count(x => x).ToString(ci) : "-";
                v[8] = tris.ToString("N0", ci);
                v[9] = verts.ToString("N0", ci);
                v[10] = geoms.ToString("N0", ci);
                v[11] = p.PedInit != null && !string.IsNullOrEmpty(p.PedInit.Pedtype) ? p.PedInit.Pedtype : "-";
                stats.SetValues(v);
            }
            else
            {
                var values = BuildStats(p);
                if (hidden)
                {
                    values[1] = p.HiddenReason ?? "hidden";
                    values[4] = "-";
                    values[5] = "-";
                    values[6] = "-";
                    values[7] = "-";
                    values[8] = "-";
                    values[9] = "-";
                    values[10] = "-";
                }
                if (mlo)
                {
                    var ma = (MloArchetype)p.Arch;
                    values[1] = "MLO interior";
                    values[4] = FormatEntitySets(ma);
                    values[8] = (ma.entities != null ? ma.entities.Length : 0).ToString(CultureInfo.InvariantCulture);
                    values[9] = (ma.rooms != null ? ma.rooms.Length : 0).ToString(CultureInfo.InvariantCulture);
                    values[10] = (ma.portals != null ? ma.portals.Length : 0).ToString(CultureInfo.InvariantCulture);
                }
                if (ydd)
                {
                    values[1] = "YDD dictionary";
                    values[8] = "models: " + (yddNames != null ? yddNames.Count : 0);
                    values[9] = "-";
                    values[10] = "-";
                }
                stats.SetValues(values);
            }

            // a result of the all-categories search: highlight its category on the left
            var sel = catList.SelectedItem as Category;
            if (IsGlobalMode() && (sel == null || sel.Name != p.Ytyp))
            {
                suppress = true;
                try
                {
                    for (int i = 0; i < catList.Items.Count; i++)
                    {
                        var c = (Category)catList.Items[i];
                        if (c.Name == p.Ytyp && c.Props.Contains(p)) { catList.SelectedIndex = i; break; }
                    }
                }
                finally { suppress = false; }
            }
        }

        static readonly string[] StatCaptions =
        {
            "Name", "Type", "ytyp", "Source",
            "Texture dictionary (ytd)", "Size X x Y x Z (m)", "Bounds radius (m)", "File size",
            "Triangles (shown LOD)", "Vertices (shown LOD)", "Geometries (shown LOD)", "Archetype flags"
        };

        static readonly string[] PedStatCaptions =
        {
            "Name", "Type", "ytyp", "Source",
            "Texture dictionary (ytd)", "Size X x Y x Z (m)", "Bounds radius (m)", "Components",
            "Triangles (shown LOD)", "Vertices (shown LOD)", "Geometries (shown LOD)", "Ped type"
        };

        static readonly string[] MloStatCaptions =
        {
            "Name", "Type", "ytyp", "Source",
            "Entity sets", "Size X x Y x Z (m)", "Bounds radius (m)", "File size",
            "Entities", "Rooms", "Portals", "Archetype flags"
        };

        static readonly string[] LodShort = { "H", "M", "L", "VL" };

        // triangles of the shown LOD, and all levels in brackets when there are several
        static string FormatTris(ModelStats st, int lod)
        {
            var ci = CultureInfo.InvariantCulture;
            var t = st.Tris[lod].ToString("N0", ci);
            var all = new List<string>();
            for (int i = 0; i < 4; i++)
                if (st.Tris[i] > 0) all.Add(LodShort[i] + " " + st.Tris[i].ToString("N0", ci));
            return all.Count > 1 ? t + "   (" + string.Join(" / ", all) + ")" : t;
        }

        // Size of the model file, shown in the details under the preview
        static string FormatFileSize(long size)
        {
            if (size <= 0) return "-";
            var ci = CultureInfo.InvariantCulture;
            if (size < 1024) return size.ToString(ci) + " B";
            double kb = size / 1024.0;
            if (kb < 1024) return kb.ToString("0.0", ci) + " KB";
            double mb = kb / 1024.0;
            if (mb < 1024) return mb.ToString("0.00", ci) + " MB";
            return (mb / 1024.0).ToString("0.00", ci) + " GB";
        }

        // Texture dictionary of a prop: the one named in its archetype, or "-" when it has none
        static string TxdName(PropItem p)
        {
            if (p.Arch == null) return null;
            var h = p.Arch._BaseArchetypeDef.textureDictionary;
            return h.Hash == 0 ? null : Library.HashName(h);
        }

        // Names of the archetype flag bits (bit 0 first), as listed by CodeWalker's ytyp editor
        static readonly string[] FlagNames =
        {
            "Wet Road Reflection", "Dont Fade", "Draw Last", "Climbable By AI",
            "Suppress HD TXDs", "Static", "Disable alpha sorting", "Tough For Bullets",
            "Is Generic", "Has Anim (YCD)", "UV anims (YCD)", "Shadow Only",
            "Damage Model", "Dont Cast Shadows", "Cast Texture Shadows", "Dont Collide With Flyer",
            "Double-sided rendering", "Dynamic", "Override Physics Bounds", "Auto Start Anim",
            "Pre Reflected Water Proxy", "Proxy For Water Reflections", "No AI Cover", "No Player Cover",
            "Is Ladder Deprecated", "Has Cloth", "Enable Door Physics", "Is Fixed For Navigation",
            "Dont Avoid By Peds", "Use Ambient Scale", "Is Debug", "Has Alpha Shadow"
        };

        // "32  -  Static": the number is a bit mask (not a hash); every set bit is one flag
        static string FormatFlags(uint f)
        {
            var names = new List<string>();
            for (int i = 0; i < 32; i++)
                if ((f & (1u << i)) != 0) names.Add(FlagNames[i]);
            return f.ToString(CultureInfo.InvariantCulture) + (names.Count > 0 ? "  -  " + string.Join(", ", names) : "  -  none");
        }

        // Only the count: the value is also used as a tooltip, so it must stay short.
        static string FormatEntitySets(MloArchetype mlo)
        {
            if (mlo == null || mlo.entitySets == null || mlo.entitySets.Length == 0) return "-";
            return mlo.entitySets.Length.ToString(CultureInfo.InvariantCulture) + " sets";
        }

        static string[] BuildStats(PropItem p)
        {
            var a = p.Arch;
            var ci = CultureInfo.InvariantCulture;
            var v = new string[StatCaptions.Length];
            v[0] = p.Name;
            v[1] = p.Fragment ? "yft (fragment)" : "ydr (drawable)";
            v[2] = p.Ytyp;
            v[3] = p.Source ?? "game";
            v[7] = FormatFileSize(p.FileSize);
            v[8] = "...";
            v[9] = "...";
            v[10] = "...";
            if (a != null)
            {
                var asset = Library.HashName(a._BaseArchetypeDef.assetName);
                if (!string.Equals(asset, p.Name, StringComparison.OrdinalIgnoreCase) && asset != "-") v[0] = p.Name + "  (file: " + asset + ")";
                v[4] = TxdName(p) ?? "-";
                var d = a.BBMax - a.BBMin;
                v[5] = d.X.ToString("0.00", ci) + " x " + d.Y.ToString("0.00", ci) + " x " + d.Z.ToString("0.00", ci);
                v[6] = a.BSRadius.ToString("0.00", ci);
                v[11] = FormatFlags(a._BaseArchetypeDef.flags);
            }
            return v;
        }

        // =====================================================================
        //  Buttons
        // =====================================================================

        void CopyName()
        {
            var p = propList.SelectedItem as PropItem;
            if (p == null) return;
            try { Clipboard.SetText(p.Name); }
            catch { }
        }

        YtypFile FindYtyp(PropItem p)
        {
            if (p == null) return null;
            uint key = JenkHash.GenHash((p.Ytyp ?? "").ToLowerInvariant());
            YtypFile y;
            if (cache != null && cache.YtypDict != null && cache.YtypDict.TryGetValue(key, out y)) return y;
            if (Library.CustomYtyps.TryGetValue(key, out y)) return y;

            // Fallback: the archetype object itself identifies its ytyp, even if the names differ.
            if (cache != null && cache.YtypDict != null)
                foreach (var candidate in cache.YtypDict.Values)
                    if (candidate != null && candidate.AllArchetypes != null &&
                        candidate.AllArchetypes.Any(a => ReferenceEquals(a, p.Arch))) return candidate;
            foreach (var candidate in Library.CustomYtyps.Values)
                if (candidate != null && candidate.AllArchetypes != null &&
                    candidate.AllArchetypes.Any(a => ReferenceEquals(a, p.Arch))) return candidate;
            return null;
        }

        void CopyYtd()
        {
            var p = propList.SelectedItem as PropItem;
            if (p == null) return;
            if (p.HiddenKind == HiddenKind.Mlo)
            {
                var ytyp = FindYtyp(p);
                if (ytyp == null)
                {
                    statusLabel.Text = "Could not find the ytyp of this MLO.";
                    return;
                }
                try
                {
                    string filename;
                    var xml = MetaXml.GetXml(ytyp, out filename);
                    if (string.IsNullOrEmpty(xml))
                    {
                        statusLabel.Text = "Could not read the ytyp of this MLO.";
                        return;
                    }
                    Clipboard.SetText(xml);
                    statusLabel.Text = "Copied ytyp XML: " + (string.IsNullOrEmpty(filename) ? p.Ytyp + ".ytyp.xml" : filename);
                }
                catch (Exception ex)
                {
                    statusLabel.Text = "Could not copy the ytyp XML: " + ex.Message;
                }
                return;
            }
            var n = p.HiddenKind == HiddenKind.Ped && preview != null ? preview.GetPedYtdName(p) : TxdName(p);
            if (string.IsNullOrEmpty(n))
            {
                statusLabel.Text = "This prop has no texture dictionary (ytd) set in its archetype.";
                return;
            }
            try { Clipboard.SetText(n); }
            catch { }
        }

        void CopyYtyp()
        {
            var p = propList.SelectedItem as PropItem;
            if (p == null) return;
            var text = p.HiddenKind == HiddenKind.Ped ? "peds.ymt" : p.Ytyp;
            try { Clipboard.SetText(text); }
            catch { }
        }

        void ExportProp()
        {
            var p = propList.SelectedItem as PropItem;
            if (p == null || cache == null) return;

            var st = Program.Settings;
            using (var dlg = new ExportForm(p.Name, st.exportFolder, st.exportTextures, st.exportSubfolder, st.exportOpen, st.exportRaw))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                if (string.IsNullOrWhiteSpace(dlg.Folder))
                {
                    MessageBox.Show(this, "Choose the export folder first.", "Export prop", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                st.exportFolder = dlg.Folder;
                st.exportTextures = dlg.WithTextures;
                st.exportSubfolder = dlg.Subfolder;
                st.exportOpen = dlg.OpenAfter;
                st.exportRaw = dlg.Raw;
                Program.SaveSettings();

                try
                {
                    Cursor = Cursors.WaitCursor;
                    var r = dlg.Raw
                        ? Exporter.ExportRaw(cache, p, dlg.Folder, dlg.WithTextures, dlg.Subfolder)
                        : Exporter.Export(cache, p, dlg.Folder, dlg.WithTextures, dlg.Subfolder);
                    var msg = "Exported: " + r.MainPath;
                    if (dlg.WithTextures)
                    {
                        msg += "   (" + r.Textures + " textures";
                        if (r.Missing.Count > 0) msg += "; not found: " + string.Join(", ", r.Missing);
                        msg += ")";
                    }
                    statusLabel.Text = msg;
                    if (dlg.OpenAfter)
                    {
                        try { Process.Start("explorer.exe", "/select,\"" + r.MainPath + "\""); }
                        catch { }
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message, "Export prop", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                finally
                {
                    Cursor = Cursors.Default;
                }
            }
        }

        // =====================================================================
        //  Hotkeys, full screen, help
        // =====================================================================

        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

        const int GWL_STYLE = -16;
        const int WS_CAPTION = 0x00C00000;
        const int WS_THICKFRAME = 0x00040000;
        const uint SWP_NOZORDER = 0x0004;
        const uint SWP_FRAMECHANGED = 0x0020;
        const uint SWP_SHOWWINDOW = 0x0040;

        bool fullscreen;
        bool helpOpen;
        int savedStyle;
        FormWindowState savedState;
        System.Drawing.Rectangle savedBounds;
        int savedSplit1, savedSplit2;

        // Free camera: keys are held down by KeyPreview, the render thread reads them from the preview.
        readonly HashSet<Keys> flyKeys = new HashSet<Keys>();

        void SyncFlyInput()
        {
            if (preview == null) return;
            var m = ModifierKeys;
            bool on = preview.FlyMode;
            preview.SetFlyInput(
                on && flyKeys.Contains(Keys.W), on && flyKeys.Contains(Keys.S),
                on && flyKeys.Contains(Keys.A), on && flyKeys.Contains(Keys.D),
                on && flyKeys.Contains(Keys.E), on && flyKeys.Contains(Keys.Q),
                on && (m & Keys.Shift) != 0, on && (m & Keys.Control) != 0);
        }

        // The focus goes back to the list of props unless it is in a text box or in one of the lists
        void RestoreListFocus()
        {
            if (preview == null || renderBusy) return;
            var f = FocusedLeaf();
            if (f is TextBox || f is ListBox) return;
            propList.Focus();
        }

        // moves the selection of a list by one row
        static void StepList(ListBox lb, int step)
        {
            if (lb.Items.Count == 0) return;
            int i = Math.Max(0, Math.Min(lb.Items.Count - 1, lb.SelectedIndex + step));
            if (i != lb.SelectedIndex) lb.SelectedIndex = i;
        }

        // true while the keyboard focus is in a text box (then the letter keys are just letters)
        Control FocusedLeaf()
        {
            Control c = this;
            while (true)
            {
                var cc = c as ContainerControl;
                if (cc == null || cc.ActiveControl == null) break;
                c = cc.ActiveControl;
            }
            return c;
        }

        bool IsTyping()
        {
            return FocusedLeaf() is TextBox;
        }

        protected override bool ProcessCmdKey(ref System.Windows.Forms.Message msg, Keys keyData)
        {
            if (keyData == Keys.F1)
            {
                ShowHelp();
                return true;
            }

            // Free camera: Shift + ` toggles it (Oemtilde / Oem8 on different keyboard layouts).
            bool flyToggle = keyData == (Keys.Shift | Keys.Oemtilde) || keyData == (Keys.Shift | Keys.Oem8);
            if (flyToggle && preview != null)
            {
                // This key is not a letter, so it must work even when the focus is in a search box.
                if (preview.FlyMode) preview.ExitFly();
                else
                {
                    preview.EnterFly();
                    if (propList.Visible) propList.Focus();   // WASD must not go into the search box
                }
                flyKeys.Clear();
                SyncFlyInput();
                return true;
            }
            if (preview != null && preview.FlyMode)
            {
                if (keyData == Keys.Escape)
                {
                    preview.ExitFly();
                    flyKeys.Clear();
                    SyncFlyInput();
                    return true;
                }
                if (!IsTyping())
                {
                    var fk = keyData & Keys.KeyCode;
                    if (fk == Keys.W || fk == Keys.A || fk == Keys.S || fk == Keys.D || fk == Keys.E || fk == Keys.Q)
                    {
                        flyKeys.Add(fk);              // the normal hotkeys W/S must not fire in fly mode
                        SyncFlyInput();
                        return true;
                    }
                }
            }

            if (keyData == Keys.Escape && fullscreen)
            {
                ToggleFullscreen();
                return true;
            }
            if (keyData == (Keys.Control | Keys.D))
            {
                // favorite: the list that has the focus decides what is toggled
                var f = FocusedLeaf();
                if (f == catList) ToggleFavCategory();
                else ToggleFavProp();
                return true;
            }
            if (preview != null && !IsTyping())
            {
                if (renderBusy) return true;                                                     // [RENDER] a render is running
                // the focus is not in a list: Up / Down still switch the props
                // (in full screen the lists are hidden: Up / Down always switch the props there)
                if ((keyData == Keys.Up || keyData == Keys.Down) && (fullscreen || !(FocusedLeaf() is ListBox)))
                {
                    StepList(propList, keyData == Keys.Down ? 1 : -1);
                    if (propList.Visible) propList.Focus();
                    return true;
                }
                if (keyData == Keys.P) { DoRender(); return true; }
                if (keyData == (Keys.P | Keys.Shift)) { OpenRenderSettings(); return true; }
                // handled here, so a list box does not jump to the next item that starts with this letter
                if (keyData == Keys.F) { ToggleFullscreen(); return true; }
                if (keyData == (Keys.Control | Keys.F)) { preview.FocusProp(); return true; }     // center the prop, keep the rotation
                if (keyData == (Keys.Control | Keys.C)) { CopyName(); return true; }              // Ctrl+C: the name of the prop
                if (keyData == (Keys.Control | Keys.E)) { ExportProp(); return true; }
                if (keyData == Keys.L) { preview.CycleLod(); return true; }
                if (keyData == Keys.R) { preview.ResetView(); return true; }
                if (keyData == Keys.V) { preview.CycleColourMode(); return true; }
                if (keyData == Keys.H) { hdrBtn.Checked = !hdrBtn.Checked; return true; }
                if (keyData == Keys.W) { if (viewBar.Enabled) wireBtn.Checked = !wireBtn.Checked; return true; }
                if (keyData == Keys.C) { if (viewBar.Enabled) collisionBtn.Checked = !collisionBtn.Checked; return true; }
                if (keyData == Keys.S) { if (viewBar.Enabled) skeletonBtn.Checked = !skeletonBtn.Checked; return true; }
                if (keyData == Keys.B) { if (viewBar.Enabled) boundsBtn.Checked = !boundsBtn.Checked; return true; }

                // views from one side, like the numpad in Blender (numpad only)
                bool ctrl = (keyData & Keys.Control) == Keys.Control;
                bool plain = (keyData & (Keys.Shift | Keys.Alt)) == 0;
                var key = keyData & Keys.KeyCode;
                const float step = 5.0f * (float)Math.PI / 180.0f;
                if (plain)
                {
                    switch (key)
                    {
                        case Keys.NumPad1: ViewTo(ctrl ? 90.0f : 270.0f, 0.0f); return true;
                        case Keys.NumPad3: ViewTo(ctrl ? 180.0f : 0.0f, 0.0f); return true;
                        case Keys.NumPad7: ViewTo(270.0f, ctrl ? -TopPitch : TopPitch); return true;
                        case Keys.NumPad9: ToggleSideView(); return true;
                        case Keys.NumPad5: preview.ToggleOrtho(); return true;
                        case Keys.NumPad4: if (!ctrl) { preview.Orbit(-step, 0.0f); return true; } break;
                        case Keys.NumPad6: if (!ctrl) { preview.Orbit(step, 0.0f); return true; } break;
                        case Keys.NumPad8: if (!ctrl) { preview.Orbit(0.0f, step); return true; } break;
                        case Keys.NumPad2: if (!ctrl) { preview.Orbit(0.0f, -step); return true; } break;
                    }
                }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        static bool IsFlyModifier(Keys key)
        {
            return key == Keys.ShiftKey || key == Keys.ControlKey || key == Keys.Menu ||
                   key == Keys.LShiftKey || key == Keys.RShiftKey ||
                   key == Keys.LControlKey || key == Keys.RControlKey;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (preview != null && preview.FlyMode && IsFlyModifier(e.KeyCode)) SyncFlyInput();
        }

        protected override void OnKeyUp(KeyEventArgs e)
        {
            base.OnKeyUp(e);
            bool wasDown = flyKeys.Remove(e.KeyCode);
            if (preview != null && preview.FlyMode && (wasDown || IsFlyModifier(e.KeyCode))) SyncFlyInput();
        }

        void ShowHelp()
        {
            if (helpOpen) return;
            helpOpen = true;
            try
            {
                using (var dlg = new HelpForm()) dlg.ShowDialog(this);
            }
            finally { helpOpen = false; }
        }

        // The preview takes the whole screen: every panel is hidden and the window title is removed
        void ToggleFullscreen()
        {
            if (preview == null) return;
            fullscreen = !fullscreen;

            SuspendLayout();
            try
            {
                if (fullscreen)
                {
                    savedSplit1 = split1.SplitterDistance;
                    savedSplit2 = split2.SplitterDistance;
                    header.Visible = false;
                    filterPanel.Visible = false;
                    infoPanel.Visible = false;
                    liveLabel.Visible = false;
                    viewBar.Visible = false;
                    split1.Panel1Collapsed = true;
                    split2.Panel1Collapsed = true;

                    // the window style is changed directly: the window handle (and the 3D surface in it) must stay the same
                    savedState = WindowState;
                    savedBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                    var screen = Screen.FromControl(this).Bounds;
                    WindowState = FormWindowState.Normal;
                    savedStyle = GetWindowLong(Handle, GWL_STYLE);
                    SetWindowLong(Handle, GWL_STYLE, savedStyle & ~(WS_CAPTION | WS_THICKFRAME));
                    SetWindowPos(Handle, IntPtr.Zero, screen.X, screen.Y, screen.Width, screen.Height, SWP_NOZORDER | SWP_FRAMECHANGED | SWP_SHOWWINDOW);
                }
                else
                {
                    SetWindowLong(Handle, GWL_STYLE, savedStyle);
                    SetWindowPos(Handle, IntPtr.Zero, savedBounds.X, savedBounds.Y, savedBounds.Width, savedBounds.Height, SWP_NOZORDER | SWP_FRAMECHANGED | SWP_SHOWWINDOW);
                    WindowState = savedState;

                    header.Visible = true;
                    filterPanel.Visible = true;
                    infoPanel.Visible = true;
                    liveLabel.Visible = true;
                    viewBar.Visible = true;
                    split1.Panel1Collapsed = false;
                    split2.Panel1Collapsed = false;
                    try
                    {
                        split1.SplitterDistance = savedSplit1;
                        split2.SplitterDistance = savedSplit2;
                        UpdateMinimumSize();
                    }
                    catch { }
                }
            }
            finally
            {
                ResumeLayout(true);
            }
        }

        // =====================================================================
        //  Mouse wheel over the preview zooms the model, whatever control has the focus
        // =====================================================================

        public bool PreFilterMessage(ref System.Windows.Forms.Message m)
        {
            if (m.Msg != WM_MOUSEWHEEL || preview == null || preview.IsDisposed || !preview.IsHandleCreated || !preview.Visible)
                return false;
            if (Form.ActiveForm != this) return false;

            var pt = Cursor.Position;
            if (!preview.RectangleToScreen(preview.ClientRectangle).Contains(pt)) return false;

            int delta = (short)((m.WParam.ToInt64() >> 16) & 0xFFFF);
            preview.Zoom(delta);
            return true;
        }

        // =====================================================================
        //  Closing
        // =====================================================================

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            try
            {
                Application.RemoveMessageFilter(this);
                statusTimer.Stop();
                renderTimer.Stop();
                gizmoTimer.Stop();
                if (preview != null) preview.Shutdown();
            }
            catch { }
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            Environment.Exit(0);   // makes sure the render and loader threads end
        }
    }
}
