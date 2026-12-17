using CodeWalker.GameFiles;
using CodeWalker.Rendering;
using CodeWalker.World;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows.Forms;
using Matrix = SharpDX.Matrix;
using Quaternion = SharpDX.Quaternion;
using Vector3 = SharpDX.Vector3;

namespace PropViewer
{
    /// <summary>
    /// Borderless child form that owns the DirectX swap chain. It is placed inside the right panel
    /// of the main window, so categories, archetypes and the 3D preview live in one window.
    /// </summary>
    internal class ModelStats
    {
        public PropItem Item;
        public long[] Tris = new long[4];      // per LOD level: 0 = high, 1 = med, 2 = low, 3 = very low
        public long[] Verts = new long[4];
        public int[] Geoms = new int[4];
    }

    internal class PreviewForm : Form, DXForm
    {
        public Form Form { get { return this; } }   // for DXForm / DXManager use

        readonly Renderer renderer;
        readonly GameFileCache cache;
        readonly Camera camera;
        readonly Entity camEntity = new Entity();
        readonly Stopwatch frameTimer = new Stopwatch();

        // Free camera (Blender fly mode): the keys come from MainForm, the movement is applied on the render thread.
        volatile bool flyMode;
        volatile bool flyFwd, flyBack, flyLeft, flyRight, flyUp, flyDown;
        volatile bool flyFast, flySlow;
        volatile float flySpeed = 1.0f;
        float flySavedDistance = 2.0f;
        System.Drawing.Point flyExitCursor;
        bool flyCursorHidden;
        bool flySkipMove;
        bool captureKeepView;      // LMB exit keeps the viewpoint; P must not re-frame it

        volatile bool formOpen;
        volatile bool sceneReady;
        bool rendererStarted;

        // the selected prop: set from the UI thread, picked up by the render thread
        volatile PropItem pending;
        PropItem active;
        YdrFile ydr;
        YftFile yft;
        bool fitDone;
        DateTime requestStart;
        DateTime nextRequest;

        // custom texture dictionary, mesh overlay
        YtdFile txd;
        bool txdTried;
        string loadError;
        DrawableBase curDrawable;

        // Whole-interior preview: an MLO is a set of placed entities, not a single drawable.
        class MloItem
        {
            public YmapEntityDef Entity;
            public Archetype Arch;
            public bool Fragment;
            public uint Key;
            public uint GameKey;
            public CustomFile Custom;
            public YdrFile Ydr;
            public YftFile Yft;
            public YtdFile Txd;
            public DateTime NextRequest;
        }
        List<MloItem> mloItems;
        bool mloKeepCamera;
        YmapEntityDef mloRoot;
        Vector3 mloMin, mloMax;
        int mloTotal, mloLoaded, mloGameCount, mloCustomCount, mloMissingCount;
        string mloStatus;

        // YDD dictionary preview
        PropItem yddProp;
        YddFile ydd;
        List<string> yddNames;
        bool[] yddEnabled;
        Vector3 yddMin, yddMax;

        // Ped preview
        PropItem pedProp;
        Ped ped;
        YddFile pedYdd;
        YftFile pedYft;
        YtdFile pedYtd;
        DateTime pedNextRequest;
        List<string> pedNames;
        bool[] pedEnabled;
        int pedListCount = -1;
        List<DrawableBase> pedDrawables = new List<DrawableBase>();
        List<DrawableBase> pedCustomDrawables = new List<DrawableBase>();
        List<DrawableBase> pedSourceDrawables = new List<DrawableBase>();
        List<Texture> pedTextures = new List<Texture>();
        bool pedFromCombined;
        Vector3 pedMin, pedMax;
        List<VertexTypePC> wireVerts;
        public volatile bool UseHdr;           // false: the background has exactly the chosen colour
        volatile int bgR = 181, bgG = 234, bgB = 215;
        volatile bool bgDirty = true;

        public void SetBackground(int r, int g, int b)
        {
            bgR = r; bgG = g; bgB = b;
            bgDirty = true;
        }

        // The background is the clear colour of the DirectX manager; its setter is private, so it is set by reflection
        void ApplyBackground()
        {
            try
            {
                var prop = typeof(DXManager).GetProperty("clearcolour");
                var setter = prop != null ? prop.GetSetMethod(true) : null;
                if (setter != null)
                    setter.Invoke(renderer.DXMan, new object[] { new SharpDX.Color((byte)bgR, (byte)bgG, (byte)bgB, (byte)255) });
            }
            catch { }
        }

        public volatile bool ShowWire;
        public volatile bool ShowCollision;
        public volatile bool ShowSkeleton;
        public volatile bool ShowBounds;
        public volatile int ColourMode;        // 0 = normal drawing, 1..3 = vertex colour 1..3
        List<VertexTypePC> boundsVerts;

        // orthographic view (views from one side); any turning of the view switches back to perspective
        volatile bool ortho;
        float orthoSize = 1.0f;      // visible height in meters
        float orthoDist = 5.0f;      // camera distance (fixed while orthographic)
        float orthoRad = 1.0f;       // radius of the model, for the depth range

        public bool IsOrtho { get { return ortho; } }

        // Num 5: switch between the current orthographic and perspective view without moving the camera.
        public void ToggleOrtho()
        {
            if (!sceneReady || flyMode) return;
            if (ortho) { ExitOrtho(); return; }

            float tv = Math.Max(0.1f, (float)Math.Tan(Math.Max(0.1f, camera.FieldOfView) * 0.5f));
            orthoSize = Math.Max(0.01f, 2.0f * Math.Max(0.05f, camera.CurrentDistance) * tv);
            float rad = 0.5f;
            if (active != null && active.HiddenKind == HiddenKind.Mlo && mloMin.X <= mloMax.X)
                rad = (mloMax - mloMin).Length() * 0.5f;
            else if (active != null && active.Arch != null && active.Arch.BSRadius > 0.0f)
                rad = active.Arch.BSRadius;
            else if (curDrawable != null && curDrawable.BoundingSphereRadius > 0.0f)
                rad = curDrawable.BoundingSphereRadius;
            orthoRad = Math.Max(0.5f, rad);
            orthoDist = Math.Max(0.5f, camera.CurrentDistance);
            camera.TargetDistance = orthoDist;
            camera.CurrentDistance = orthoDist;
            camera.UpdateProj = true;
            ortho = true;
        }

        void ExitOrtho()
        {
            if (!ortho) return;
            ortho = false;
            // perspective distance that shows the same height as the orthographic view did
            float tv = (float)Math.Tan(Math.Max(0.1f, camera.FieldOfView) * 0.5f);
            float d = Math.Max(0.05f, orthoSize / (2.0f * tv));
            camera.TargetDistance = d;
            camera.CurrentDistance = d;
            camera.UpdateProj = true;
        }

        // Replaces the perspective projection of the camera by an orthographic one (after camera.Update)
        void ApplyOrtho()
        {
            if (!ortho) return;
            float size = Math.Max(0.001f, orthoSize);
            float aspect = Math.Max(0.1f, camera.AspectRatio);
            float zr = Math.Max(0.5f, orthoRad);
            float nearV = Math.Max(0.01f, orthoDist - 4.0f * zr);
            float farV = orthoDist + 4.0f * zr;
            camera.ProjMatrix = Matrix.OrthoRH(aspect * size, size, farV, nearV);   // far first: the renderer uses reversed depth
            camera.ViewProjMatrix = Matrix.Multiply(camera.ViewMatrix, camera.ProjMatrix);
            camera.ViewProjInvMatrix = Matrix.Invert(camera.ViewProjMatrix);
            camera.ViewFrustum.Update(ref camera.ViewProjMatrix);
            camera.ViewFrustum.Position = camera.Position;
        }
        volatile bool viewRequested;
        float reqHeading, reqPitch;

        public string ColourText
        {
            get { return ColourMode == 0 ? "Vertex colour: off" : "Vertex colour " + ColourMode; }
        }

        public void CycleColourMode()
        {
            ColourMode = (ColourMode + 1) % 4;
        }

        // Looks at the model from one side (heading: compass angle of the camera, 0 = +X, 90 = +Y; pitch in radians)
        public void SetView(float headingDegrees, float pitch)
        {
            reqHeading = headingDegrees;
            reqPitch = pitch;
            viewRequested = true;
            if (pitch > 1.0f) viewName = "top";                 // [RENDER] used for the name of the file
            else if (pitch < -1.0f) viewName = "bottom";
            else if (Math.Abs(headingDegrees - 270.0f) < 1.0f) viewName = "front";
            else if (Math.Abs(headingDegrees - 90.0f) < 1.0f) viewName = "back";
            else if (Math.Abs(headingDegrees - 180.0f) < 1.0f) viewName = "left";
            else viewName = "right";
        }

        // Turns the view by the given angles (radians), like the numpad 4 / 6 / 8 / 2 keys in Blender
        public void Orbit(float yaw, float pitch)
        {
            if (!sceneReady) return;
            float sens = camera.Sensitivity;
            if (sens <= 0.0f) return;
            // Numpad steps keep the current projection (orthographic or perspective).
            camera.MouseRotate((int)Math.Round(yaw / sens), (int)Math.Round(pitch / sens));
        }
        public volatile ModelStats Stats;      // triangle counts of the model that is shown
        PropItem statsItem;

        // level of detail that is shown (the renderer would otherwise draw all levels on top of each other)
        static readonly string[] LodNames = { "High", "Med", "Low", "VLow" };
        DrawableModel[][] lodModels;
        int lod;
        bool lodDirty;
        volatile bool lodCycleRequested;
        public volatile int CurrentLod;
        public volatile string LodText = "LOD: -";
        public volatile bool LodChanged;      // true when the shown LOD is not the default one
        int lodDefault;

        public void CycleLod()
        {
            lodCycleRequested = true;
        }

        bool lButton, rButton;
        int mouseX, mouseY;

        public volatile string StatusText = "";

        public string RendererStatus
        {
            get
            {
                try { return renderer.GetStatusText(); }
                catch { return ""; }
            }
        }

        public PreviewForm(GameFileCache gameFileCache)
        {
            cache = gameFileCache;

            TopLevel = false;
            FormBorderStyle = FormBorderStyle.None;
            Dock = DockStyle.Fill;
            BackColor = System.Drawing.Color.FromArgb(51, 102, 153);

            renderer = new Renderer(this, cache);
            camera = renderer.camera;

            MouseDown += OnMouseDown;
            MouseUp += OnMouseUp;
            MouseMove += OnMouseMove;
            MouseDoubleClick += (s, e) => ResetView();
        }

        // Call after the form has been added to its parent and shown, so the swap chain gets its final size.
        public bool StartRenderer()
        {
            if (rendererStarted) return true;
            if (!renderer.Init()) return false;

            renderer.controllightdir = true;      // simple fixed light, no sky, no weather
            // The renderer's default sun is in front of the default view and casts a shadow
            // across the front of the prop. Rotate it 90 degrees so it comes from behind-right.
            renderer.lightdirx = 2.25f - (float)(Math.PI * 0.5f);
            renderer.renderskydome = false;
            renderer.renderclouds = false;
            renderer.rendermoon = false;
            renderer.rendercollisionmeshes = false;
            renderer.renderskeletons = false;
            renderer.renderfragwindows = false;
            renderer.SelectionFlagsTestAll = true;

            rendererStarted = true;
            renderer.Start();                     // InitScene + render loop
            return true;
        }

        public void Shutdown()
        {
            try { ExitFly(); } catch { }
            try { Close(); } catch { }
        }

        public void ShowProp(PropItem item)
        {
            pending = item;
        }

        public void ResetView()
        {
            fitDone = false;
        }

        volatile bool focusRequested;

        // F: centers the prop and fits it into the view again, the rotation (and perspective / orthographic) stays
        public void FocusProp()
        {
            focusRequested = true;
        }

        // Axes of the camera in model space (x = right, y = up, z = towards the viewer), for the axes gizmo
        public bool TryGetViewBasis(out Vector3 x, out Vector3 y, out Vector3 z)
        {
            x = y = z = Vector3.Zero;
            if (!sceneReady) return false;
            var vd = camera.ViewDirection;
            var up = camera.UpDirection;
            if (vd.LengthSquared() < 1e-6f) return false;
            z = Vector3.Normalize(-vd);
            x = Vector3.Cross(up, z);
            if (x.LengthSquared() < 1e-8f) return false;
            x.Normalize();
            y = Vector3.Cross(z, x);
            return true;
        }

        public void Zoom(int delta)
        {
            if (delta == 0 || !sceneReady || captureJob != null) return;
            if (flyMode)
            {
                // In free camera mode the wheel changes the movement speed by 0.1 per notch.
                flySpeed = Math.Min(16.0f, Math.Max(0.1f, flySpeed + Math.Sign(delta) * 0.1f));
                return;
            }
            if (ortho)
            {
                float v = delta < 0 ? 1.1f : 1.0f / 1.1f;
                orthoSize = Math.Min(5000.0f, Math.Max(0.001f, orthoSize * v));
            }
            else camera.MouseZoom(delta);
        }

        // ---------- free camera (Shift + ` in MainForm) ----------

        public bool FlyMode { get { return flyMode; } }
        public float FlySpeed { get { return flySpeed; } }

        public void SetFlyInput(bool fwd, bool back, bool left, bool right, bool up, bool down, bool fast, bool slow)
        {
            flyFwd = fwd; flyBack = back; flyLeft = left; flyRight = right; flyUp = up; flyDown = down;
            flyFast = fast; flySlow = slow;
        }

        public void ToggleFly()
        {
            if (flyMode) ExitFly();
            else EnterFly();
        }

        public void EnterFly()
        {
            if (!sceneReady || captureJob != null || flyMode) return;
            flyMode = true;
            SetFlyInput(false, false, false, false, false, false, false, false);
            flySpeed = 1.0f;
            ExitOrtho();

            // Free camera: put the camera at the pivot and make the orbit distance ~0, so turning
            // the view changes the look direction instead of orbiting around the model, and moving
            // the pivot flies the camera itself where it is looking.
            flySavedDistance = Math.Max(0.05f, camera.CurrentDistance);
            camEntity.Position = camera.Position;
            camera.TargetDistance = 0.0001f;
            camera.CurrentDistance = 0.0001f;
            camera.UpdateProj = true;

            flyExitCursor = Cursor.Position;
            try { if (!flyCursorHidden) { Cursor.Hide(); flyCursorHidden = true; } } catch { }
            var centre = new System.Drawing.Point(ClientSize.Width / 2, ClientSize.Height / 2);
            try { Cursor.Position = PointToScreen(centre); } catch { }
            mouseX = centre.X;
            mouseY = centre.Y;
            flySkipMove = true;                       // ignore the synthetic move from re-centring
        }

        public void ExitFly(bool keepCamera = false)
        {
            if (!flyMode) return;
            flyMode = false;
            SetFlyInput(false, false, false, false, false, false, false, false);

            if (keepCamera)
            {
                // Left click: stay exactly where the camera is. Move the orbit pivot to the point
                // ahead and restore a usable distance, so zoom/orbit work from here normally.
                // Stop the rotation smoothing first: otherwise the camera keeps turning around the
                // new pivot for a few frames and visibly slides sideways.
                camera.TargetRotation = camera.CurrentRotation;
                Vector3 rdir = Vector3.Normalize(-camera.ViewDirection);
                Vector3 pos = camera.Position;
                float d = Math.Max(0.5f, flySavedDistance);
                camEntity.Position = pos - rdir * d;
                camera.TargetDistance = d;
                camera.CurrentDistance = d;
                camera.UpdateProj = true;
                fitDone = true;                     // do not frame the model on the next frame
                captureKeepView = true;             // renders from this viewpoint until another prop is selected
                focusRequested = false;
                viewRequested = false;
            }
            else
            {
                camera.TargetDistance = flySavedDistance;
                camera.CurrentDistance = flySavedDistance;
                camera.UpdateProj = true;
                captureKeepView = false;
                ResetView();                        // frame the selected prop again on the way out
            }
            try { Cursor.Position = flyExitCursor; } catch { }
            try { if (flyCursorHidden) { Cursor.Show(); flyCursorHidden = false; } } catch { }
        }

        void ApplyFly(float elapsed)
        {
            if (!sceneReady || camEntity == null) return;
            float f = (flyFwd ? 1.0f : 0.0f) - (flyBack ? 1.0f : 0.0f);
            float r = (flyRight ? 1.0f : 0.0f) - (flyLeft ? 1.0f : 0.0f);
            float u = (flyUp ? 1.0f : 0.0f) - (flyDown ? 1.0f : 0.0f);
            if (f == 0.0f && r == 0.0f && u == 0.0f) return;

            Vector3 x, y, z;
            if (!TryGetViewBasis(out x, out y, out z)) return;   // x = right, y = up, z = towards the viewer

            float len = (float)Math.Sqrt(f * f + r * r + u * u);
            f /= len; r /= len; u /= len;
            // Scale the step with the distance we came from, so it works on props and whole interiors alike.
            float scale = Math.Max(0.05f, flySavedDistance);
            float speed = flySpeed * scale * (flyFast ? 4.0f : 1.0f) * (flySlow ? 0.25f : 1.0f);
            float d = speed * Math.Min(elapsed, 0.1f);
            camEntity.Position += ((z * -f) + (x * r) + (y * u)) * d;
        }

        // ---------- DXForm ----------

        public void InitScene(Device device)
        {
            int width = Math.Max(1, ClientSize.Width);
            int height = Math.Max(1, ClientSize.Height);

            try
            {
                renderer.DeviceCreated(device, width, height);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error loading shaders!\n" + ex, "Prop Viewer", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            camera.FollowEntity = camEntity;
            camEntity.Position = Vector3.Zero;
            camEntity.Orientation = Quaternion.LookAtLH(Vector3.Zero, Vector3.Up, Vector3.ForwardLH);
            camera.TargetDistance = 2.0f;
            camera.CurrentDistance = 2.0f;
            camera.TargetRotation.Y = 0.2f;
            camera.CurrentRotation.Y = 0.2f;
            camera.TargetRotation.X = 0.5f * (float)Math.PI;
            camera.CurrentRotation.X = 0.5f * (float)Math.PI;

            renderer.shaders.deferred = false;

            sceneReady = true;
            formOpen = true;
            new Thread(ContentThread) { IsBackground = true }.Start();

            frameTimer.Start();
        }

        public void CleanupScene()
        {
            formOpen = false;
            sceneReady = false;
            renderer.DeviceDestroyed();
        }

        public void BuffersResized(int w, int h)
        {
            if (!sceneReady) return;
            renderer.BuffersResized(w, h);
        }

        public void RenderScene(DeviceContext context)
        {
            float elapsed = (float)frameTimer.Elapsed.TotalSeconds;
            frameTimer.Restart();

            if (!Monitor.TryEnter(renderer.RenderSyncRoot, 50)) return;   // couldn't get a lock, try again next time
            try
            {
                cache.BeginFrame();

                var cjob = captureJob;      // [RENDER] the viewport must have the size of the picture, not of the window
                if (cjob != null) context.Rasterizer.SetViewport(0, 0, cjob.W, cjob.H);

                renderer.shaders.hdr = UseHdr;
                if (bgDirty) { bgDirty = false; ApplyBackground(); }

                renderer.rendercollisionmeshes = ShowCollision;
                renderer.rendercollisionmeshlayerdrawable = ShowCollision;
                renderer.renderskeletons = ShowSkeleton;
                int cm = ColourMode;
                renderer.shaders.RenderMode = cm == 0 ? WorldRenderMode.Default : WorldRenderMode.VertexColour;
                if (cm > 0) renderer.shaders.RenderVertexColourIndex = cm;

                if (flyMode) ApplyFly(elapsed);
                renderer.Update(elapsed, mouseX, mouseY);
                ApplyOrtho();

                renderer.BeginRender(context);
                if (UseHdr) ClearHdrBackground(context);

                renderer.RenderSkyAndClouds();

                RenderProp();

                renderer.RenderQueued();

                bool wire = ShowWire && wireVerts != null && wireVerts.Count > 0;
                bool box = ShowBounds && boundsVerts != null && boundsVerts.Count > 0;
                if (wire || box)
                {
                    // lines drawn over the model, without depth test so every edge is visible
                    if (wire) renderer.SelectionLineVerts.AddRange(wireVerts);
                    if (box) renderer.SelectionLineVerts.AddRange(boundsVerts);
                    renderer.RenderSelectionGeometry(CodeWalker.MapSelectionMode.MloInstance);
                }

                renderer.RenderFinalPass();

                renderer.EndRender();

                CaptureStep(context);       // [RENDER]
            }
            finally
            {
                Monitor.Exit(renderer.RenderSyncRoot);
            }
        }

        public bool ConfirmQuit()
        {
            return true;
        }

        // ---------- content loading ----------

        [HandleProcessCorruptedStateExceptions]
        void ContentThread()
        {
            while (formOpen && !IsDisposed)
            {
                bool pendingWork = false;
                try
                {
                    if (cache != null && cache.IsInited)
                    {
                        if (!renderer.timecycle.Inited)
                        {
                            renderer.timecycle.Init(cache, s => { });
                            renderer.timecycle.SetTime(renderer.timeofday);
                        }
                        pendingWork |= cache.ContentThreadProc();
                    }
                    pendingWork |= renderer.ContentThreadProc();
                }
                catch (Exception ex)
                {
                    Console.WriteLine("Content thread: " + ex.Message);
                    if (ex is AccessViolationException)
                    {
                        // A broken custom texture can crash D3D while it is being uploaded.
                        // The exception is swallowed so the app survives; the texture cache is cleared on the next ped switch.
                        Console.WriteLine("Content thread: bad texture skipped");
                    }
                }

                if (!pendingWork) Thread.Sleep(1);
            }
        }

        // ---------- drawing the selected prop (render thread) ----------

        static bool FindModelKey(GameFileCache cache, Archetype a, bool fragment, out uint key)
        {
            var dict = fragment ? cache.YftDict : cache.YdrDict;
            key = a.Hash.Hash;
            if (dict != null && dict.ContainsKey(key)) return true;
            key = a._BaseArchetypeDef.name.Hash;
            return dict != null && dict.ContainsKey(key);
        }

        static CustomFile FindCustomFile(Dictionary<uint, CustomFile> files, Archetype a)
        {
            CustomFile f;
            if (files.TryGetValue(a.Hash.Hash, out f)) return f;
            if (files.TryGetValue(a._BaseArchetypeDef.name.Hash, out f)) return f;
            return null;
        }

        MloItem BuildMloItem(MCEntityDef e, int index)
        {
            if (e == null) return null;
            var ye = new YmapEntityDef(mloRoot, e, index);
            uint hash = e._Data.archetypeName.Hash;
            var arch = cache.GetArchetype(hash);
            if (arch == null) Library.AllArchetypes.TryGetValue(hash, out arch);
            if (arch == null) Library.CustomArchetypes.TryGetValue(hash, out arch);
            if (arch == null)
            {
                // Some interiors reference archetypes by name rather than by the hash stored in the ytyp.
                var name = JenkIndex.TryGetString(hash);
                if (!string.IsNullOrEmpty(name))
                {
                    foreach (var kv in Library.AllArchetypes)
                        if (string.Equals(Library.ArchetypeName(kv.Value), name, StringComparison.OrdinalIgnoreCase)) { arch = kv.Value; break; }
                    if (arch == null)
                        foreach (var kv in Library.CustomArchetypes)
                            if (string.Equals(Library.ArchetypeName(kv.Value), name, StringComparison.OrdinalIgnoreCase)) { arch = kv.Value; break; }
                }
            }
            if (arch == null) { mloMissingCount++; return null; }
            ye.SetArchetype(arch);

            bool frag = arch._BaseArchetypeDef.assetType == rage__fwArchetypeDef__eAssetType.ASSET_TYPE_FRAGMENT;
            uint gameKey = 0;
            bool hasGame = FindModelKey(cache, arch, frag, out gameKey);
            uint key = 0;
            var customFiles = frag ? Library.CustomYft : Library.CustomYdr;
            var custom = FindCustomFile(customFiles, arch);
            // Prefer the game model: custom files can share hashes with game props but be broken or of another type.
            // Custom files are used only when the model does not exist in the game archives.
            if (hasGame)
            {
                key = gameKey;
                custom = null;
            }
            else if (custom != null)
                key = customFiles.ContainsKey(arch.Hash.Hash) ? arch.Hash.Hash : arch._BaseArchetypeDef.name.Hash;
            else return null;

            if (hasGame) mloGameCount++;
            else if (custom != null) mloCustomCount++;

            var item = new MloItem { Entity = ye, Arch = arch, Fragment = frag, Key = key, GameKey = hasGame ? gameKey : 0, Custom = custom };
            try
            {
                if (custom != null)
                {
                    if (frag) item.Yft = custom.Load<YftFile>(162);
                    else item.Ydr = custom.Load<YdrFile>(165);
                    // A modded file with the same hash can be broken or of the wrong type: fall back to the game model.
                    if ((frag && (item.Yft == null || item.Yft.Fragment == null)) ||
                        (!frag && (item.Ydr == null || item.Ydr.Drawable == null)))
                    {
                        item.Custom = null;
                        custom = null;
                        if (hasGame)
                        {
                            key = gameKey;
                            item.Key = gameKey;
                            if (frag) item.Yft = cache.GetYft(gameKey);
                            else item.Ydr = cache.GetYdr(gameKey);
                        }
                    }
                }
                else if (frag) item.Yft = cache.GetYft(key);
                else item.Ydr = cache.GetYdr(key);

                uint th = arch._BaseArchetypeDef.textureDictionary.Hash;
                CustomFile tfile;
                if (th != 0 && Library.CustomYtd.TryGetValue(th, out tfile))
                {
                    item.Txd = tfile.Load<YtdFile>(13);
                    if (item.Txd != null && item.Txd.TextureDict == null) item.Txd = null;
                }
            }
            catch { }

            if (item.Ydr != null || item.Yft != null) mloLoaded++;
            mloMin = Vector3.Min(mloMin, ye.BBMin);
            mloMax = Vector3.Max(mloMax, ye.BBMax);
            return item;
        }

        // An MLO is rendered as all of its placed entities, not as one drawable.
        void RenderMlo(MloArchetype mlo)
        {
            if (mloItems == null)
            {
                mloRoot = new YmapEntityDef();
                mloRoot.Position = Vector3.Zero;
                mloRoot.Orientation = Quaternion.Identity;
                mloRoot.Scale = Vector3.One;

                var items = new List<MloItem>();
                var ents = mlo.entities ?? new MCEntityDef[0];
                mloTotal = ents.Length;
                mloLoaded = 0;
                mloGameCount = 0;
                mloCustomCount = 0;
                mloMissingCount = 0;
                mloMin = new Vector3(float.MaxValue);
                mloMax = new Vector3(float.MinValue);

                int index = 0;
                foreach (var e in ents)
                {
                    var item = BuildMloItem(e, index++);
                    if (item != null) items.Add(item);
                }
                if (mlo.entitySets != null)
                    foreach (var set in mlo.entitySets)
                    {
                        if (set == null || !set.ForceVisible || set.Entities == null) continue;
                        foreach (var e in set.Entities)
                        {
                            var item = BuildMloItem(e, index++);
                            if (item != null) items.Add(item);
                        }
                    }
                mloItems = items;
                mloStatus = "MLO: " + mloLoaded + "/" + mloTotal + " models (game " + mloGameCount +
                            ", custom " + mloCustomCount + ", unresolved " + mloMissingCount + ")";
                if (!mloKeepCamera) fitDone = false;
                mloKeepCamera = false;
                statsItem = null;
                Stats = null;
            }

            if (!fitDone && mloLoaded > 0 && mloMin.X <= mloMax.X)
            {
                FitBox(mloMin, mloMax);
                fitDone = true;
            }
            if (focusRequested)
            {
                focusRequested = false;
                if (mloLoaded > 0 && mloMin.X <= mloMax.X) FitBox(mloMin, mloMax);
            }
            if (viewRequested)
            {
                viewRequested = false;
                if (mloLoaded > 0 && mloMin.X <= mloMax.X) FitBox(mloMin, mloMax, reqHeading, reqPitch);
            }

            int drawn = 0;
            foreach (var item in mloItems)
            {
                uint txd = item.Arch._BaseArchetypeDef.textureDictionary.Hash;
                TextureDictionary extra = (item.Txd != null) ? item.Txd.TextureDict : null;
                if (!item.Fragment)
                {
                    if (item.Ydr == null && item.Custom != null)
                    {
                        try { item.Ydr = item.Custom.Load<YdrFile>(165); } catch { }
                        if (item.Ydr == null || item.Ydr.Drawable == null)
                        {
                            item.Custom = null;
                            if (item.GameKey != 0) item.Key = item.GameKey;
                        }
                    }
                    if (item.Custom == null && item.Key != 0 &&
                        (item.Ydr == null || (!item.Ydr.Loaded && DateTime.UtcNow >= item.NextRequest)))
                    {
                        item.Ydr = cache.GetYdr(item.Key);
                        item.NextRequest = DateTime.UtcNow.AddSeconds(1.0);
                    }
                    if (item.Ydr != null && item.Ydr.Loaded && item.Ydr.Drawable != null)
                    {
                        renderer.RenderDrawable(item.Ydr.Drawable, item.Arch, item.Entity, txd, extra);
                        drawn++;
                    }
                }
                else
                {
                    if (item.Yft == null && item.Custom != null)
                    {
                        try { item.Yft = item.Custom.Load<YftFile>(162); } catch { }
                        if (item.Yft == null || item.Yft.Fragment == null)
                        {
                            item.Custom = null;
                            if (item.GameKey != 0) item.Key = item.GameKey;
                        }
                    }
                    if (item.Custom == null && item.Key != 0 &&
                        (item.Yft == null || (!item.Yft.Loaded && DateTime.UtcNow >= item.NextRequest)))
                    {
                        item.Yft = cache.GetYft(item.Key);
                        item.NextRequest = DateTime.UtcNow.AddSeconds(1.0);
                    }
                    if (item.Yft != null && item.Yft.Loaded && item.Yft.Fragment != null)
                    {
                        renderer.RenderFragment(item.Arch, item.Entity, item.Yft.Fragment, txd);
                        drawn++;
                    }
                }
            }

            curDrawable = null;
            wireVerts = null;
            boundsVerts = mloLoaded > 0 && mloMin.X <= mloMax.X ? BuildBox(mloMin, mloMax) : null;
            StatusText = (mloStatus ?? "") + "  drawn " + drawn;
        }

        public void RefreshSets()
        {
            mloKeepCamera = true;            // the scene is rebuilt, but the camera stays where the user put it
            mloItems = null;
        }

        public List<string> EnsureYdd(PropItem p)
        {
            if (ydd != null && ReferenceEquals(yddProp, p) && yddNames != null) return yddNames;
            yddProp = p;
            ydd = null;
            yddNames = new List<string>();
            yddEnabled = null;

            uint key = (p.Arch != null) ? p.Arch.DrawableDict.Hash : 0;
            CustomFile custom = null;
            if (p.Arch != null)
            {
                if (!Library.CustomYdd.TryGetValue(key, out custom))
                    Library.CustomYdd.TryGetValue(p.Arch._BaseArchetypeDef.name.Hash, out custom);
            }
            YddFile file = null;
            try
            {
                if (custom != null) file = custom.Load<YddFile>(165);
                else if (key != 0) file = cache.GetYdd(key);
            }
            catch { }
            ydd = file;
            if (file != null && file.Drawables != null)
            {
                foreach (var d in file.Drawables)
                    yddNames.Add(d != null && !string.IsNullOrEmpty(d.Name) ? d.Name : "drawable " + (yddNames.Count + 1));
                yddEnabled = Enumerable.Repeat(true, yddNames.Count).ToArray();
            }
            return yddNames;
        }

        public bool[] YddEnabled { get { return yddEnabled; } }

        public void SetYddEnabled(int index, bool value)
        {
            if (yddEnabled != null && index >= 0 && index < yddEnabled.Length) yddEnabled[index] = value;
        }

        void RenderYdd(PropItem p)
        {
            if (ydd == null || !ReferenceEquals(yddProp, p)) EnsureYdd(p);
            if (ydd == null || ydd.Drawables == null)
            {
                StatusText = "Could not load the drawable dictionary";
                return;
            }

            if (!fitDone)
            {
                Vector3 bmin = new Vector3(float.MaxValue), bmax = new Vector3(float.MinValue);
                bool any = false;
                foreach (var d in ydd.Drawables)
                {
                    if (d == null) continue;
                    var c = d.BoundingCenter;
                    float r = Math.Max(0.01f, d.BoundingSphereRadius);
                    bmin = Vector3.Min(bmin, c - new Vector3(r));
                    bmax = Vector3.Max(bmax, c + new Vector3(r));
                    any = true;
                }
                if (any) { yddMin = bmin; yddMax = bmax; FitBox(bmin, bmax); }
                fitDone = true;
            }
            if (focusRequested)
            {
                focusRequested = false;
                if (yddMin.X <= yddMax.X) FitBox(yddMin, yddMax);
            }
            if (viewRequested)
            {
                viewRequested = false;
                if (yddMin.X <= yddMax.X) FitBox(yddMin, yddMax, reqHeading, reqPitch);
            }

            uint txd = (p.Arch != null) ? p.Arch._BaseArchetypeDef.textureDictionary.Hash : 0;
            int shown = 0;
            for (int i = 0; i < ydd.Drawables.Length; i++)
            {
                if (yddEnabled == null || i >= yddEnabled.Length || !yddEnabled[i]) continue;
                var d = ydd.Drawables[i];
                if (d == null) continue;
                renderer.RenderDrawable(d, p.Arch, null, txd);
                shown++;
            }
            curDrawable = null;
            wireVerts = null;
            Stats = null;
            StatusText = "YDD: " + shown + " of " + ydd.Drawables.Length + " models shown";
        }

        public List<string> EnsurePed(PropItem p, bool force = false)
        {
            if (p == null) return new List<string>();
            if (pedCustomDrawables == null) pedCustomDrawables = new List<DrawableBase>();
            if (pedSourceDrawables == null) pedSourceDrawables = new List<DrawableBase>();
            if (Library.CustomYdd == null) Library.CustomYdd = new Dictionary<uint, CustomFile>();
            if (force && ReferenceEquals(pedProp, p))
            {
                SortPedDrawables(false);
                return pedNames;
            }
            if (ReferenceEquals(pedProp, p) && pedNames != null &&
                (p.Custom != null || p.PedYmt != null || ped != null)) return pedNames;
            pedProp = p;
            ped = null;
            pedYdd = null;
            pedYft = null;
            pedYtd = null;
            fitDone = false;
            pedNames = new List<string>();

            if (p.Custom != null || p.PedYmt != null)
            {
                pedCustomDrawables = new List<DrawableBase>();
                pedSourceDrawables = new List<DrawableBase>();
                pedTextures = new List<Texture>();
                pedYdd = null;
                var prefix = (p.Name ?? "").ToLowerInvariant() + "^";
                var yddFiles = Library.CustomYdd.Values.Where(f => f.Name.StartsWith(prefix)).ToList();
                if (yddFiles.Count == 0 && p.Custom != null) yddFiles.Add(p.Custom);
                foreach (var yf in yddFiles)
                {
                    try
                    {
                        var ydd = yf.Load<YddFile>(165);
                        if (ydd != null && ydd.Drawables != null)
                            foreach (var d in ydd.Drawables)
                                if (d != null)
                                {
                                    pedCustomDrawables.Add(d);
                                }
                    }
                    catch { }
                }
                if (p.PedYft != null) try { pedYft = p.PedYft.Load<YftFile>(162); } catch { }
            }
            else
            {
                // Fast path: a single combined ydd for the ped. Some peds only have per-component
                // ydd files, then the standard Ped loader is needed.
                pedYdd = cache.GetYdd(p.FileHash);
                pedYft = cache.GetYft(p.FileHash);
                pedYtd = cache.GetYtd(p.FileHash);
                pedFromCombined = pedYdd != null;
                bool direct = pedYdd != null && pedYdd.Drawables != null && pedYdd.Drawables.Any(d => d != null);
                if (!direct)
                {
                    ped = new Ped();
                    try { ped.Init(p.FileHash, cache); ped.LoadDefaultComponents(cache); } catch { }
                    pedYdd = ped.Ydd;
                    pedYft = ped.Yft;
                    pedYtd = ped.Ytd;

                    // All component variants, not only the ones selected as default by the ped definition.
                    Dictionary<MetaHash, RpfFileEntry> dd;
                    if (cache.PedDrawableDicts != null && cache.PedDrawableDicts.TryGetValue(p.FileHash, out dd))
                    {
                        var all = new List<DrawableBase>();
                        foreach (var e in dd.Values)
                        {
                            try
                            {
                                var yddFile = cache.GetFileUncached<YddFile>(e);
                                if (yddFile != null && yddFile.Drawables != null)
                                    foreach (var d in yddFile.Drawables) if (d != null) all.Add(d);
                            }
                            catch { }
                        }
                        if (all.Count > 0)
                        {
                            var texByName = new Dictionary<string, Texture>(StringComparer.OrdinalIgnoreCase);
                            if (ped != null && ped.Drawables != null && ped.Textures != null)
                                for (int i = 0; i < ped.Drawables.Length && i < ped.Textures.Length; i++)
                                {
                                    var nm = (ped.Drawables[i] as Drawable)?.Name;
                                    if (!string.IsNullOrEmpty(nm) && ped.Textures[i] != null) texByName[nm] = ped.Textures[i];
                                }
                            pedSourceDrawables = all;
                            pedTextures = all.Select(d =>
                            {
                                var nm = (d as Drawable)?.Name;
                                Texture t;
                                return !string.IsNullOrEmpty(nm) && texByName.TryGetValue(nm, out t) ? t : null;
                            }).ToList();
                        }
                    }
                }
            }
            if (pedSourceDrawables.Count > 0 && (p.Custom != null || p.PedYmt != null || ped != null)) { /* already built */ }
            else if (pedCustomDrawables.Count > 0) pedSourceDrawables = pedCustomDrawables.ToList();
            else if (ped != null && ped.Drawables != null && ped.Drawables.Any(d => d != null))
            {
                pedSourceDrawables = ped.Drawables.Where(d => d != null).Cast<DrawableBase>().ToList();
                pedTextures = new List<Texture>();
                for (int i = 0; i < ped.Drawables.Length; i++)
                    if (ped.Drawables[i] != null) pedTextures.Add(i < ped.Textures.Length ? ped.Textures[i] : null);
            }
            else if (pedYdd != null && pedYdd.Drawables != null)
                pedSourceDrawables = pedYdd.Drawables.Where(d => d != null).Cast<DrawableBase>().ToList();
            else if (pedYft != null && pedYft.Fragment != null && pedYft.Fragment.Drawable != null)
                pedSourceDrawables = new List<DrawableBase> { pedYft.Fragment.Drawable };
            SortPedDrawables(true);
            return pedNames;
        }

        // Sort ped components by name; only the first component of each kind is on by default.
        void SortPedDrawables(bool resetEnabled)
        {
            if (pedSourceDrawables == null) pedSourceDrawables = new List<DrawableBase>();
            var names = pedSourceDrawables.Select(d =>
            {
                var n = (d as Drawable)?.Name;
                return !string.IsNullOrEmpty(n) ? n : "drawable";
            }).ToList();
            var order = Enumerable.Range(0, names.Count).OrderBy(i => names[i], StringComparer.OrdinalIgnoreCase).ToList();
            var old = pedEnabled;
            pedSourceDrawables = order.Select(i => pedSourceDrawables[i]).ToList();
            if (pedTextures.Count == order.Count)
                pedTextures = order.Select(i => pedTextures[i]).ToList();
            pedNames = order.Select(i => names[i]).ToList();
            pedEnabled = new bool[pedNames.Count];
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < pedNames.Count; i++)
            {
                var key = pedNames[i].Split('_')[0];
                if (resetEnabled || old == null || old.Length != pedEnabled.Length)
                    pedEnabled[i] = seen.Add(key);
                else
                {
                    pedEnabled[i] = old[order[i]];
                    seen.Add(key);
                }
            }
        }

        List<string> GetPedNames()
        {
            return pedNames ?? new List<string>();
        }

        public bool[] PedEnabled { get { return pedEnabled; } }

        public string GetPedYtdName(PropItem p)
        {
            if (pedYtd != null)
            {
                if (pedYtd.RpfFileEntry != null && !string.IsNullOrEmpty(pedYtd.RpfFileEntry.Name)) return pedYtd.RpfFileEntry.Name;
                if (!string.IsNullOrEmpty(pedYtd.Name)) return pedYtd.Name;
            }
            if (p != null && p.PedYmt != null)
            {
                var f = Library.CustomYtd.Values.FirstOrDefault(x => x.Name.StartsWith(p.Name.ToLowerInvariant() + "^"));
                if (f != null) return f.Name;
            }
            return p != null ? p.Name + ".ytd" : "";
        }

        public void GetPedStats(out long tris, out long verts, out int geoms, out string ytd)
        {
            tris = 0;
            verts = 0;
            geoms = 0;
            if (pedDrawables == null) pedDrawables = new List<DrawableBase>();
            for (int i = 0; i < pedDrawables.Count; i++)
            {
                if (pedDrawables[i] == null) continue;
                if (pedEnabled != null && i < pedEnabled.Length && !pedEnabled[i]) continue;
                try
                {
                    long t, v; int g;
                    var lm = GetLodModels(pedDrawables[i]);
                    CountModels(lm[lod], out t, out v, out g);
                    tris += t;
                    verts += v;
                    geoms += g;
                }
                catch { }
            }
            ytd = "";
            if (pedYtd != null)
            {
                if (pedYtd.RpfFileEntry != null) ytd = pedYtd.RpfFileEntry.Name;
                if (string.IsNullOrEmpty(ytd)) ytd = pedYtd.Name;
            }
        }

        public void SetPedEnabled(int index, bool value)
        {
            if (pedEnabled != null && index >= 0 && index < pedEnabled.Length)
            {
                pedEnabled[index] = value;
                wireVerts = null;                 // rebuild the wireframe from the enabled components
            }
        }

        List<DrawableBase> GetPedDrawables()
        {
            return pedSourceDrawables.ToList();
        }

        static DrawableModel[][] BuildPedLodModels(List<DrawableBase> list)
        {
            var parts = new List<DrawableModel>[4];
            foreach (var d in list)
            {
                var lm = GetLodModels(d);
                for (int i = 0; i < 4; i++)
                    if (lm[i] != null && lm[i].Length > 0)
                    {
                        if (parts[i] == null) parts[i] = new List<DrawableModel>();
                        parts[i].AddRange(lm[i]);
                    }
            }
            var res = new DrawableModel[4][];
            for (int i = 0; i < 4; i++) res[i] = parts[i] != null ? parts[i].ToArray() : null;
            if (!res.Any(x => x != null && x.Length > 0))
                res[0] = list.SelectMany(d => d.AllModels ?? new DrawableModel[0]).ToArray();
            return res;
        }

        void RenderPedModel(PropItem p)
        {
            if (!ReferenceEquals(pedProp, p)) EnsurePed(p);
            if (p.Custom == null && DateTime.UtcNow >= pedNextRequest)
            {
                if (pedYdd == null || !pedYdd.Loaded) pedYdd = cache.GetYdd(p.FileHash);
                if (pedYft == null || !pedYft.Loaded) pedYft = cache.GetYft(p.FileHash);
                if (pedYtd == null || !pedYtd.Loaded) pedYtd = cache.GetYtd(p.FileHash);
                pedNextRequest = DateTime.UtcNow.AddSeconds(1.0);
            }
            if (pedFromCombined && p.Custom == null && p.PedYmt == null && pedYdd != null && pedYdd.Loaded && pedYdd.Drawables != null)
            {
                var all = pedYdd.Drawables.Where(d => d != null).Cast<DrawableBase>().ToList();
                if (all.Count > pedSourceDrawables.Count)
                {
                    var texByName = new Dictionary<string, Texture>(StringComparer.OrdinalIgnoreCase);
                    if (ped != null && ped.Drawables != null && ped.Textures != null)
                        for (int i = 0; i < ped.Drawables.Length && i < ped.Textures.Length; i++)
                        {
                            var nm = (ped.Drawables[i] as Drawable)?.Name;
                            if (!string.IsNullOrEmpty(nm) && ped.Textures[i] != null) texByName[nm] = ped.Textures[i];
                        }
                    for (int i = 0; i < pedSourceDrawables.Count && i < pedTextures.Count; i++)
                    {
                        var nm = (pedSourceDrawables[i] as Drawable)?.Name;
                        if (!string.IsNullOrEmpty(nm) && pedTextures[i] != null) texByName[nm] = pedTextures[i];
                    }
                    pedSourceDrawables = all;
                    pedTextures = all.Select(d =>
                    {
                        var nm = (d as Drawable)?.Name;
                        Texture t;
                        return !string.IsNullOrEmpty(nm) && texByName.TryGetValue(nm, out t) ? t : null;
                    }).ToList();
                    SortPedDrawables(false);
                    pedListCount = -1;
                }
            }
            var list = GetPedDrawables();
            pedDrawables = list;
            if (list.Count == 0)
            {
                StatusText = p.Custom != null ? "Could not load the custom ped" : "Loading ped...";
                return;
            }
            if (list.Count != (pedNames != null ? pedNames.Count : 0))
            {
                pedSourceDrawables = list.ToList();
                SortPedDrawables(false);
            }
            if (pedListCount != list.Count)
            {
                pedListCount = list.Count;
                lodModels = BuildPedLodModels(list);
                lod = 0;
                lodDefault = 0;
                lodDirty = true;
            }
            if (lodCycleRequested)
            {
                lodCycleRequested = false;
                for (int k = 1; k <= 4; k++)
                {
                    int j = (lod + k) % 4;
                    if (HasLod(j)) { lod = j; break; }
                }
                lodDirty = true;
            }
            if (lodDirty)
            {
                lodDirty = false;
                renderer.SelectionModelDrawFlags.Clear();
                for (int i = 0; i < 4; i++)
                {
                    if (i == lod || lodModels == null || lodModels[i] == null) continue;
                    foreach (var m in lodModels[i]) if (m != null) renderer.SelectionModelDrawFlags[m] = false;
                }
                wireVerts = null;
                int count = 0, pos = 0;
                for (int i = 0; i < 4; i++)
                {
                    if (!HasLod(i)) continue;
                    count++;
                    if (i <= lod) pos = count;
                }
                CurrentLod = lod;
                LodChanged = lod != lodDefault;
                LodText = "LOD: " + LodNames[lod] + (count > 1 ? "  (" + pos + "/" + count + ")" : "");
            }

            if (!fitDone)
            {
                Vector3 bmin = new Vector3(float.MaxValue), bmax = new Vector3(float.MinValue);
                foreach (var d in list)
                {
                    var c = d.BoundingCenter;
                    float r = Math.Max(0.01f, d.BoundingSphereRadius);
                    bmin = Vector3.Min(bmin, c - new Vector3(r));
                    bmax = Vector3.Max(bmax, c + new Vector3(r));
                }
                pedMin = bmin; pedMax = bmax;
                FitBox(bmin, bmax);
                fitDone = true;
            }
            if (focusRequested) { focusRequested = false; if (pedMin.X <= pedMax.X) FitBox(pedMin, pedMax); }
            if (viewRequested) { viewRequested = false; if (pedMin.X <= pedMax.X) FitBox(pedMin, pedMax, reqHeading, reqPitch); }

            if (ShowWire && wireVerts == null)
            {
                var wmodels = new List<DrawableModel>();
                for (int i = 0; i < pedDrawables.Count; i++)
                {
                    if (pedEnabled != null && i < pedEnabled.Length && !pedEnabled[i]) continue;
                    var lm = GetLodModels(pedDrawables[i]);
                    if (lm[lod] != null) wmodels.AddRange(lm[lod]);
                }
                wireVerts = BuildWire(null, wmodels.ToArray());
            }

            int shown = 0;
            for (int i = 0; i < list.Count; i++)
            {
                if (pedEnabled != null && i < pedEnabled.Length && !pedEnabled[i]) continue;
                var extra = (pedYtd != null && pedYtd.TextureDict != null) ? pedYtd.TextureDict : null;
                var diff = (i < pedTextures.Count) ? pedTextures[i] : null;
                renderer.RenderDrawable(list[i], null, null, 0, extra, diff);
                shown++;
            }

            curDrawable = null;
            Stats = null;
            StatusText = "Ped: " + p.Name + " (" + shown + "/" + list.Count + " drawables)";
        }

        void RenderProp()
        {
            var p = pending;
            if (p != null && !ReferenceEquals(p, active))
            {
                active = p;
                ydr = null;
                yft = null;
                txd = null;
                txdTried = false;
                wireVerts = null;
                boundsVerts = null;
                curDrawable = null;
                loadError = null;
                fitDone = false;
                captureKeepView = false;
                statsItem = null;
                Stats = null;
                lodModels = null;
                LodText = "LOD: -";
                mloItems = null;
                mloKeepCamera = false;
                mloRoot = null;
                mloTotal = 0;
                mloLoaded = 0;
                mloGameCount = 0;
                mloCustomCount = 0;
                mloMissingCount = 0;
                mloStatus = null;
                yddProp = null;
                ydd = null;
                yddNames = null;
                yddEnabled = null;
                pedProp = null;
                ped = null;
                pedYdd = null;
                pedYft = null;
                pedYtd = null;
                pedNames = null;
                pedEnabled = null;
                pedListCount = -1;
                pedDrawables = new List<DrawableBase>();
                pedCustomDrawables = new List<DrawableBase>();
                pedSourceDrawables = new List<DrawableBase>();
                pedTextures = new List<Texture>();
                pedFromCombined = false;
                requestStart = DateTime.UtcNow;
                nextRequest = DateTime.MinValue;
            }

            if (active == null)
            {
                StatusText = "";
                return;
            }

            var now = DateTime.UtcNow;

            if (active.HiddenKind == HiddenKind.Mlo && active.Arch is MloArchetype mlo)
            {
                RenderMlo(mlo);
                return;
            }
            if (active.HiddenKind == HiddenKind.Ydd)
            {
                RenderYdd(active);
                return;
            }
            if (active.HiddenKind == HiddenKind.Ped)
            {
                RenderPedModel(active);
                return;
            }

            // texture dictionary that comes with custom content
            if (active.Txd != null && !txdTried)
            {
                txdTried = true;
                try
                {
                    var t = active.Txd.Load<YtdFile>(13);
                    if (t != null && t.TextureDict != null) { t.Loaded = true; txd = t; }
                }
                catch { }
            }
            TextureDictionary txdExtra = txd != null ? txd.TextureDict : null;

            DrawableBase drawn = null;

            if (!active.Fragment)
            {
                if (ydr == null && active.Custom != null)
                {
                    if (loadError == null)
                    {
                        try
                        {
                            var f = active.Custom.Load<YdrFile>(165);
                            if (f != null && f.Drawable != null) { f.Loaded = true; ydr = f; }
                            else loadError = "Could not read the drawable";
                        }
                        catch (Exception ex) { loadError = ex.Message; }
                    }
                }
                else if (active.Custom == null && (ydr == null || (!ydr.Loaded && now >= nextRequest)))
                {
                    var f = cache.GetYdr(active.FileHash);
                    if (f != null) ydr = f;
                    nextRequest = now.AddSeconds(1.0);
                }

                if (ydr != null && ydr.Loaded && ydr.Drawable != null)
                {
                    drawn = ydr.Drawable;
                    PrepareDrawable(drawn);
                    renderer.RenderDrawable(ydr.Drawable, active.Arch, null, active.FileHash, txdExtra, null, null);
                }
            }
            else
            {
                if (yft == null && active.Custom != null)
                {
                    if (loadError == null)
                    {
                        try
                        {
                            var f = active.Custom.Load<YftFile>(162);
                            if (f != null && f.Fragment != null) { f.Loaded = true; yft = f; }
                            else loadError = "Could not read the fragment";
                        }
                        catch (Exception ex) { loadError = ex.Message; }
                    }
                }
                else if (active.Custom == null && (yft == null || (!yft.Loaded && now >= nextRequest)))
                {
                    var f = cache.GetYft(active.FileHash);
                    if (f != null) yft = f;
                    nextRequest = now.AddSeconds(1.0);
                }

                if (yft != null && yft.Loaded && yft.Fragment != null)
                {
                    drawn = yft.Fragment.Drawable;
                    PrepareDrawable(drawn);
                    renderer.RenderFragment(active.Arch, null, yft.Fragment, active.FileHash, null);
                }
            }

            if (drawn != null)
            {
                curDrawable = drawn;
                if (ShowWire && wireVerts == null) wireVerts = BuildWire(drawn, lodModels != null ? lodModels[lod] : null);
                StatusText = "";
            }
            else if (loadError != null)
            {
                StatusText = "Could not load the model: " + loadError;
            }
            else
            {
                StatusText = (now - requestStart).TotalSeconds > 20.0 ? "Could not load the model" : "Loading model...";
            }
        }

        static void CountModels(DrawableModel[] models, out long tris, out long verts, out int geoms)
        {
            tris = 0; verts = 0; geoms = 0;
            if (models == null) return;
            foreach (var m in models)
            {
                if (m == null || m.Geometries == null) continue;
                foreach (var g in m.Geometries)
                {
                    if (g == null) continue;
                    tris += g.TrianglesCount > 0 ? (long)g.TrianglesCount : (long)(g.IndicesCount / 3);
                    verts += g.VerticesCount;
                    geoms++;
                }
            }
        }

        // The models of every level of detail: 0 = high, 1 = med, 2 = low, 3 = very low
        static DrawableModel[][] GetLodModels(DrawableBase d)
        {
            var res = new DrawableModel[4][];
            var block = d.DrawableModels;
            if (block != null)
            {
                res[0] = block.High;
                res[1] = block.Med;
                res[2] = block.Low;
                res[3] = block.VLow;
            }
            bool any = false;
            for (int i = 0; i < 4; i++) if (res[i] != null && res[i].Length > 0) any = true;
            if (!any) res[0] = d.AllModels;
            return res;
        }

        bool HasLod(int i)
        {
            return lodModels != null && lodModels[i] != null && lodModels[i].Length > 0;
        }

        // Called every frame before the model is drawn: frames the camera, counts triangles, applies the LOD choice
        void PrepareDrawable(DrawableBase d)
        {
            curDrawable = d;

            if (focusRequested && lodModels != null)
            {
                focusRequested = false;
                FitForCapture(1.12f);
            }
            focusRequested = false;

            if (!fitDone)
            {
                FitCamera(active, d);
                fitDone = true;
            }

            if (viewRequested)
            {
                viewRequested = false;
                FitCamera(active, d, reqHeading, reqPitch);
            }

            if (!ReferenceEquals(statsItem, active))
            {
                statsItem = active;
                lodModels = GetLodModels(d);
                Stats = ComputeStats(active, lodModels);
                lod = 0;
                for (int i = 0; i < 4; i++) if (HasLod(i)) { lod = i; break; }
                lodDefault = lod;
                lodDirty = true;
            }

            if (lodCycleRequested)
            {
                lodCycleRequested = false;
                for (int k = 1; k <= 4; k++)
                {
                    int j = (lod + k) % 4;
                    if (HasLod(j)) { lod = j; break; }
                }
                lodDirty = true;
            }

            if (lodDirty)
            {
                lodDirty = false;
                // models of the other levels are flagged "do not draw"
                renderer.SelectionModelDrawFlags.Clear();
                for (int i = 0; i < 4; i++)
                {
                    if (i == lod || lodModels[i] == null) continue;
                    foreach (var m in lodModels[i])
                        if (m != null) renderer.SelectionModelDrawFlags[m] = false;
                }
                wireVerts = null;

                int count = 0, pos = 0;
                for (int i = 0; i < 4; i++)
                {
                    if (!HasLod(i)) continue;
                    count++;
                    if (i <= lod) pos = count;
                }
                CurrentLod = lod;
                LodChanged = lod != lodDefault;
                LodText = "LOD: " + LodNames[lod] + (count > 1 ? "  (" + pos + "/" + count + ")" : "");
            }
        }

        // The 12 edges of a box, black
        static List<VertexTypePC> BuildBox(Vector3 mn, Vector3 mx)
        {
            var res = new List<VertexTypePC>();
            const uint black = 0xFF000000;
            var c = new Vector3[8];
            for (int i = 0; i < 8; i++)
                c[i] = new Vector3((i & 1) == 0 ? mn.X : mx.X, (i & 2) == 0 ? mn.Y : mx.Y, (i & 4) == 0 ? mn.Z : mx.Z);
            int[] edges = { 0, 1, 2, 3, 4, 5, 6, 7, 0, 2, 1, 3, 4, 6, 5, 7, 0, 4, 1, 5, 2, 6, 3, 7 };
            for (int i = 0; i < edges.Length; i++)
                res.Add(new VertexTypePC { Position = c[edges[i]], Colour = black });
            return res;
        }

        static ModelStats ComputeStats(PropItem item, DrawableModel[][] lods)
        {
            var st = new ModelStats { Item = item };
            try
            {
                for (int i = 0; i < 4; i++) CountModels(lods[i], out st.Tris[i], out st.Verts[i], out st.Geoms[i]);
            }
            catch { }
            return st;
        }

        // Every triangle edge of the given models, each edge once
        // Same transforms the renderer applies to rigid models (bone bind / fragment pose).
        static Matrix WireModelTransform(DrawableBase d, DrawableModel m)
        {
            if (m == null || m.HasSkin != 0) return Matrix.Identity;
            int idx = m.BoneIndex;

            var frag = d as FragDrawable;
            var pose = (frag != null && frag.OwnerFragment != null) ? frag.OwnerFragment.BoneTransforms : null;
            if (pose != null && pose.Items != null && idx < pose.Items.Length)
            {
                var p = pose.Items[idx];
                return new Matrix(
                    p.Row1.X, p.Row2.X, p.Row3.X, 0.0f,
                    p.Row1.Y, p.Row2.Y, p.Row3.Y, 0.0f,
                    p.Row1.Z, p.Row2.Z, p.Row3.Z, 0.0f,
                    p.Row1.W, p.Row2.W, p.Row3.W, 1.0f);
            }

            var sk = d != null ? d.Skeleton : null;
            if (sk == null || sk.Transformations == null || idx >= sk.Transformations.Length) return Matrix.Identity;
            var trans = sk.Transformations[idx];
            trans.Column4 = SharpDX.Vector4.UnitW;
            var pinds = sk.ParentIndices;
            int parent = (pinds != null && idx < pinds.Length) ? pinds[idx] : -1;
            while (parent >= 0 && pinds != null && parent < pinds.Length)
            {
                var pt = parent < sk.Transformations.Length ? sk.Transformations[parent] : Matrix.Identity;
                pt.Column4 = SharpDX.Vector4.UnitW;
                trans = Matrix.Multiply(trans, pt);
                parent = pinds[parent];
            }
            return trans;
        }

        static List<VertexTypePC> BuildWire(DrawableBase d, DrawableModel[] models)
        {
            var res = new List<VertexTypePC>();
            if (models == null) return res;

            uint col = (uint)new SharpDX.Color(0x1D, 0x4C, 0x48, 255).ToRgba();
            const int maxVerts = 800000;

            foreach (var m in models)
            {
                if (m == null || m.Geometries == null) continue;
                var mx = WireModelTransform(d, m);
                foreach (var g in m.Geometries)
                {
                    if (g == null) continue;
                    var vd = g.VertexData;
                    var ib = g.IndexBuffer;
                    if (vd == null || ib == null || vd.VertexBytes == null || ib.Indices == null) continue;

                    int stride = vd.VertexStride;
                    int vc = vd.VertexCount;
                    var bytes = vd.VertexBytes;
                    var idx = ib.Indices;
                    if (stride < 12 || (long)vc * stride > bytes.Length) continue;

                    var seen = new HashSet<long>();
                    for (int t = 0; t + 2 < idx.Length && res.Count < maxVerts; t += 3)
                    {
                        int a = idx[t], b = idx[t + 1], c = idx[t + 2];
                        if (a >= vc || b >= vc || c >= vc || a == b || b == c || a == c) continue;
                        AddEdge(res, seen, bytes, stride, a, b, col, mx);
                        AddEdge(res, seen, bytes, stride, b, c, col, mx);
                        AddEdge(res, seen, bytes, stride, c, a, col, mx);
                    }
                }
            }
            return res;
        }

        static void AddEdge(List<VertexTypePC> list, HashSet<long> seen, byte[] bytes, int stride, int a, int b, uint col, Matrix mx)
        {
            long key = a < b ? ((long)a << 20) | (long)b : ((long)b << 20) | (long)a;
            if (!seen.Add(key)) return;
            list.Add(new VertexTypePC { Position = ReadPos(bytes, stride, a, mx), Colour = col });
            list.Add(new VertexTypePC { Position = ReadPos(bytes, stride, b, mx), Colour = col });
        }

        static Vector3 ReadPos(byte[] bytes, int stride, int i, Matrix mx)
        {
            int o = i * stride;
            var p = new Vector3(BitConverter.ToSingle(bytes, o), BitConverter.ToSingle(bytes, o + 4), BitConverter.ToSingle(bytes, o + 8));
            var r = Vector3.Transform(p, mx);
            return new Vector3(r.X, r.Y, r.Z);
        }

        // Direction (in model space) from the target to the camera for the given camera rotation.
        // Uses the same formula as the camera itself, including the orientation of the follow entity.
        Vector3 CameraDirection(float rx, float ry)
        {
            float cry = (float)Math.Cos(ry);
            var local = new Vector3(-(float)Math.Sin(-rx) * cry, (float)Math.Sin(ry), -(float)Math.Cos(-rx) * cry);
            return Vector3.Transform(local, camEntity.Orientation);
        }

        static float WrapAngle(float a)
        {
            while (a > Math.PI) a -= 2.0f * (float)Math.PI;
            while (a <= -Math.PI) a += 2.0f * (float)Math.PI;
            return a;
        }

        // Camera yaw that puts the camera at the given compass heading around the model (degrees, 0 = +X, 90 = +Y)
        float YawForHeading(float degrees)
        {
            float target = degrees * (float)Math.PI / 180.0f;
            float best = 0.0f, bestDiff = float.MaxValue;
            const int steps = 720;
            for (int i = 0; i < steps; i++)
            {
                float rx = i * 2.0f * (float)Math.PI / steps;
                var v = CameraDirection(rx, 0.0f);
                float diff = Math.Abs(WrapAngle((float)Math.Atan2(v.Y, v.X) - target));
                if (diff < bestDiff) { bestDiff = diff; best = rx; }
            }
            return best;
        }

        // Picks a viewing angle that suits the shape and zooms so the whole bounding box is visible.
        void FitCamera(PropItem item, DrawableBase drawable, float headingOverride = float.NaN, float pitchOverride = float.NaN)
        {
            Vector3 bmin, bmax;
            var a = item.Arch;
            if (a != null && (a.BBMax - a.BBMin).LengthSquared() > 1e-8f)
            {
                bmin = a.BBMin;
                bmax = a.BBMax;
            }
            else if (drawable != null)
            {
                var c = drawable.BoundingCenter;
                float r = Math.Max(0.01f, drawable.BoundingSphereRadius);
                bmin = c - new Vector3(r);
                bmax = c + new Vector3(r);
            }
            else
            {
                bmin = new Vector3(-1.0f);
                bmax = new Vector3(1.0f);
            }
            FitBox(bmin, bmax, headingOverride, pitchOverride);
        }

        // Frames an arbitrary bounding box (a whole MLO has many separate entities).
        void FitBox(Vector3 bmin, Vector3 bmax, float headingOverride = float.NaN, float pitchOverride = float.NaN)
        {
            if (flyMode) return;        // free camera: never snap back to the model while flying
            Vector3 center = (bmin + bmax) * 0.5f;
            Vector3 size = bmax - bmin;
            boundsVerts = BuildBox(bmin, bmax);

            // viewing angle: three-quarter view from the front side; flat things are shown face-on
            float heading = 235.0f;    // camera position around the model (0 = +X, 90 = +Y); most props face -Y
            float pitch = 0.35f;       // radians above the horizon
            float sx = Math.Max(size.X, 0.0001f), sy = Math.Max(size.Y, 0.0001f), sz = Math.Max(size.Z, 0.0001f);
            if (sy <= sx && sy <= sz && sy < 0.2f * Math.Max(sx, sz)) { heading = 260.0f; pitch = 0.15f; }          // thin along Y: doors, signs, pictures
            else if (sx <= sy && sx <= sz && sx < 0.2f * Math.Max(sy, sz)) { heading = 190.0f; pitch = 0.15f; }     // thin along X
            else if (sz <= sx && sz <= sy && sz < 0.2f * Math.Max(sx, sy)) { heading = 235.0f; pitch = 1.1f; }      // lies flat: mats, floors

            if (!float.IsNaN(headingOverride)) heading = headingOverride;
            if (!float.IsNaN(pitchOverride)) pitch = pitchOverride;

            float rotX = YawForHeading(heading);
            camera.TargetRotation.X = rotX;
            camera.CurrentRotation.X = rotX;
            camera.TargetRotation.Y = pitch;
            camera.CurrentRotation.Y = pitch;

            // distance at which every corner of the bounding box is inside the view with a small margin
            Vector3 vd = Vector3.Normalize(-CameraDirection(rotX, pitch));
            Vector3 rt = Vector3.Normalize(Vector3.Cross(vd, Vector3.UnitZ));
            Vector3 up = Vector3.Normalize(Vector3.Cross(rt, vd));
            float tv = (float)Math.Tan(Math.Max(0.1f, camera.FieldOfView) * 0.5f);
            float th = tv * Math.Max(0.1f, camera.AspectRatio);
            const float margin = 1.12f;

            float dist = 0.05f;
            float maxX = 0.0f, maxY = 0.0f;
            for (int i = 0; i < 8; i++)
            {
                var corner = new Vector3(
                    (i & 1) == 0 ? -size.X * 0.5f : size.X * 0.5f,
                    (i & 2) == 0 ? -size.Y * 0.5f : size.Y * 0.5f,
                    (i & 4) == 0 ? -size.Z * 0.5f : size.Z * 0.5f);
                float x = Vector3.Dot(corner, rt);
                float y = Vector3.Dot(corner, up);
                float z = Vector3.Dot(corner, vd);      // depth along the view direction
                maxX = Math.Max(maxX, Math.Abs(x));
                maxY = Math.Max(maxY, Math.Abs(y));
                dist = Math.Max(dist, Math.Abs(x) * margin / th - z);
                dist = Math.Max(dist, Math.Abs(y) * margin / tv - z);
            }

            camEntity.Position = center;
            if (!float.IsNaN(headingOverride))
            {
                // a view from one side: orthographic, as in Blender
                float aspect = Math.Max(0.1f, camera.AspectRatio);
                orthoSize = Math.Max(0.01f, Math.Max(2.0f * maxY * margin, 2.0f * maxX * margin / aspect));
                orthoRad = Math.Max(0.5f, size.Length() * 0.5f);
                orthoDist = Math.Max(dist, orthoRad * 2.0f);
                camera.TargetDistance = orthoDist;
                camera.CurrentDistance = orthoDist;
                ortho = true;
            }
            else
            {
                ortho = false;
                camera.TargetDistance = dist;
                camera.CurrentDistance = dist;
            }
            camera.UpdateProj = true;
        }

        // ====================================================================
        //  [RENDER] rendering of the prop into an image file (see RenderJob.cs)
        // ====================================================================

        volatile RenderJob captureJob;
        string viewName;                      // name of the view from one side: front, back, left, right, top, bottom

        public bool Capturing { get { return captureJob != null; } }
        public string ViewName { get { return ortho ? viewName : null; } }

        // UI thread: the 3D surface gets the size of the picture (the window keeps its size)
        public void BeginCapture(RenderJob job)
        {
            job.SavedHdr = UseHdr;
            job.SavedR = bgR; job.SavedG = bgG; job.SavedB = bgB;
            captureJob = job;
            try
            {
                SurfaceSizer.Resize(renderer.DXMan, job.W, job.H);
                BuffersResized(job.W, job.H);          // the renderer (camera, HDR buffers) follows
            }
            catch
            {
                captureJob = null;
                try { SurfaceSizer.RestoreToWindow(renderer.DXMan); } catch { }
                throw;
            }
        }

        // UI thread: back to the size of the window
        public void EndCapture()
        {
            captureJob = null;
            SurfaceSizer.RestoreToWindow(renderer.DXMan);
        }

        public string SurfaceText
        {
            get
            {
                try { var bb = renderer.DXMan.backbuffer; return bb.Description.Width + " x " + bb.Description.Height; }
                catch { return "-"; }
            }
        }

        void SaveCamera(RenderJob job)
        {
            job.CamPos = camEntity.Position;
            job.CamTargetDist = camera.TargetDistance;
            job.CamCurrentDist = camera.CurrentDistance;
            job.WasOrtho = ortho;
            job.OrthoSize = orthoSize;
            job.OrthoDist = orthoDist;
            job.OrthoRad = orthoRad;
        }

        void RestoreCamera(RenderJob job)
        {
            camEntity.Position = job.CamPos;
            camera.TargetDistance = job.CamTargetDist;
            camera.CurrentDistance = job.CamCurrentDist;
            ortho = job.WasOrtho;
            orthoSize = job.OrthoSize;
            orthoDist = job.OrthoDist;
            orthoRad = job.OrthoRad;
            camera.UpdateProj = true;
        }

        // positions of all vertices of the models
        static List<Vector3> CollectPositions(DrawableModel[] models)
        {
            var res = new List<Vector3>();
            if (models == null) return res;
            foreach (var m in models)
            {
                if (m == null || m.Geometries == null) continue;
                foreach (var g in m.Geometries)
                {
                    if (g == null || g.VertexData == null || g.VertexData.VertexBytes == null) continue;
                    var vd = g.VertexData;
                    int stride = vd.VertexStride, vc = vd.VertexCount;
                    if (stride < 12 || (long)vc * stride > vd.VertexBytes.Length) continue;
                    for (int i = 0; i < vc; i++) res.Add(ReadPos(vd.VertexBytes, stride, i, Matrix.Identity));
                }
            }
            return res;
        }

        // Frames the model so that it touches the edges of the picture: the view direction stays, the camera is centered on
        // what is really drawn (not on the bounding box) and moved so that the widest side just fits.
        void FitForCapture(float fixedMargin = 0.0f)
        {
            // the corners of the bounding box and, to be sure, every vertex of the shown LOD
            var pts = lodModels != null ? CollectPositions(lodModels[lod]) : new List<Vector3>();
            {
                Vector3 mn, mx;
                var a = active.Arch;
                if (active.HiddenKind == HiddenKind.Mlo && mloMin.X <= mloMax.X)
                {
                    // An interior has no single drawable: frame all of its placed entities.
                    mn = mloMin; mx = mloMax;
                }
                else if (a != null && (a.BBMax - a.BBMin).LengthSquared() > 1e-8f) { mn = a.BBMin; mx = a.BBMax; }
                else if (curDrawable != null)
                {
                    var c = curDrawable.BoundingCenter;
                    float r = Math.Max(0.01f, curDrawable.BoundingSphereRadius);
                    mn = c - new Vector3(r); mx = c + new Vector3(r);
                }
                else return;
                for (int i = 0; i < 8; i++)
                    pts.Add(new Vector3((i & 1) == 0 ? mn.X : mx.X, (i & 2) == 0 ? mn.Y : mx.Y, (i & 4) == 0 ? mn.Z : mx.Z));
            }

            float rotX = camera.CurrentRotation.X, pitch = camera.CurrentRotation.Y;
            Vector3 vd = Vector3.Normalize(-CameraDirection(rotX, pitch));
            Vector3 rt = Vector3.Normalize(Vector3.Cross(vd, Vector3.UnitZ));
            Vector3 up = Vector3.Normalize(Vector3.Cross(rt, vd));

            float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
            foreach (var p in pts)
            {
                float x = Vector3.Dot(p, rt), y = Vector3.Dot(p, up), z = Vector3.Dot(p, vd);
                if (x < minX) minX = x; if (x > maxX) maxX = x;
                if (y < minY) minY = y; if (y > maxY) maxY = y;
                if (z < minZ) minZ = z; if (z > maxZ) maxZ = z;
            }
            Vector3 target = rt * ((minX + maxX) * 0.5f) + up * ((minY + maxY) * 0.5f) + vd * ((minZ + maxZ) * 0.5f);

            float aspect = Math.Max(0.1f, camera.AspectRatio);
            float tv = (float)Math.Tan(Math.Max(0.1f, camera.FieldOfView) * 0.5f);
            float th = tv * aspect;
            // free space around the widest side: 2 %, at least 3 pixels (the lines of the bounding box must not be cut off)
            var cj = captureJob;
            int minSide = cj != null ? Math.Min(cj.W, cj.H) : 1024;
            float margin = fixedMargin > 0.0f ? fixedMargin : 1.0f + Math.Max(0.02f, 3.0f / Math.Max(16, minSide));

            float dist = 0.05f, rad = 0.5f;
            foreach (var p in pts)
            {
                Vector3 rel = p - target;
                float x = Vector3.Dot(rel, rt), y = Vector3.Dot(rel, up), z = Vector3.Dot(rel, vd);
                dist = Math.Max(dist, Math.Abs(x) * margin / th - z);
                dist = Math.Max(dist, Math.Abs(y) * margin / tv - z);
                rad = Math.Max(rad, rel.Length());
            }

            camEntity.Position = target;
            if (ortho)
            {
                orthoSize = Math.Max(0.01f, Math.Max((maxY - minY) * margin, (maxX - minX) * margin / aspect));
                orthoRad = rad;
                orthoDist = Math.Max(dist, rad * 2.0f);
                camera.TargetDistance = orthoDist;
                camera.CurrentDistance = orthoDist;
            }
            else
            {
                camera.TargetDistance = dist;
                camera.CurrentDistance = dist;
            }
            camera.UpdateProj = true;
        }

        // what the next frames show: the model with HDR, or the model on black / on white without HDR
        void ConfigurePass(RenderJob job)
        {
            if (job.Hdr && job.Pass == 0)
            {
                UseHdr = true;
                SetBackground(job.Background.R, job.Background.G, job.Background.B);
                return;
            }
            int k = job.Hdr ? job.Pass - 1 : job.Pass;      // 0 = black, 1 = white
            UseHdr = false;
            if (k == 0) SetBackground(0, 0, 0); else SetBackground(255, 255, 255);
        }

        void FinishCapture(RenderJob job, string error)
        {
            if (renderer.shaders.HDR != null) renderer.shaders.HDR.LumBlendSpeed = 1.0f;
            UseHdr = job.SavedHdr;
            SetBackground(job.SavedR, job.SavedG, job.SavedB);
            RestoreCamera(job);
            job.Error = error;
            job.Stage = 2;
            job.Done = true;
        }

        // Called at the end of every frame (render thread): steps through the passes and reads the finished frames
        void CaptureStep(DeviceContext context)
        {
            var job = captureJob;
            if (job == null || job.Done) return;
            try
            {
                if (renderer.shaders.HDR != null) renderer.shaders.HDR.LumBlendSpeed = 1000.0f;     // the exposure adapts at once

                if (job.Stage == 0)
                {
                    var bb = renderer.DXMan.backbuffer;
                    job.Wait++;
                    if (bb == null || bb.Description.Width != job.W || bb.Description.Height != job.H ||
                        Math.Abs(camera.AspectRatio - (float)job.W / job.H) > 0.01f)
                    {
                        if (job.Wait % 120 == 0) job.Add("waiting for the new size: surface " + (bb != null ? bb.Description.Width + " x " + bb.Description.Height : "-") + ", aspect " + camera.AspectRatio.ToString("0.###"));
                        if (job.Wait > 1200) throw new Exception("The 3D surface could not be resized to " + job.W + " x " + job.H + " (it stays at " + (bb != null ? bb.Description.Width + " x " + bb.Description.Height : "-") + ").");
                        return;
                    }
                    bool mlo = active != null && active.HiddenKind == HiddenKind.Mlo;
                    if (active == null || (curDrawable == null && !mlo)) throw new Exception("No model is shown.");
                    if (mlo && mloLoaded <= 0) throw new Exception("The interior has no loaded models yet.");

                    job.Add("surface " + bb.Description.Width + " x " + bb.Description.Height + ", samples " + bb.Description.SampleDescription.Count + ", format " + bb.Description.Format + ", HDR object " + (renderer.shaders.HDR != null));
                    SaveCamera(job);
                    if (flyMode || captureKeepView)
                    {
                        // Free camera (or a viewpoint kept with LMB) is the user's own view, e.g. inside an interior.
                        job.Add("camera kept (free camera), view " + (ortho ? "orthographic" : "perspective"));
                    }
                    else
                    {
                        FitForCapture();
                        job.Add("camera fitted, view " + (ortho ? "orthographic" : "perspective"));
                    }
                    job.Stage = 1;
                    job.Pass = 0;
                    job.Settle = 0;
                    ConfigurePass(job);
                    return;
                }

                if (job.Stage == 1)
                {
                    job.Settle++;
                    if (job.Settle < (job.W * (long)job.H > 1000000L ? 10 : 6)) return;                     // a few frames until the new settings are in effect
                    job.Frames[job.Pass] = FrameReader.Read(renderer.DXMan, context);
                    job.Add("pass " + job.Pass + " read (HDR " + UseHdr + ", HDR object " + (renderer.shaders.HDR != null) + ")");
                    job.Pass++;
                    job.Settle = 0;
                    if (job.Pass < job.PassCount) { ConfigurePass(job); return; }
                    FinishCapture(job, null);
                }
            }
            catch (Exception ex)
            {
                job.Add("exception: " + ex);
                FinishCapture(job, ex.Message);
            }
        }

        // The HDR buffer is cleared by the renderer with a fixed blue (0.2, 0.4, 0.6), whatever background was chosen.
        // It is cleared again here with the chosen color. (Its field is private, so reflection is used.)
        System.Reflection.FieldInfo hdrPrimaryField;
        void ClearHdrBackground(DeviceContext context)
        {
            try
            {
                var hdr = renderer.shaders.HDR;
                if (hdr == null) return;
                if (hdrPrimaryField == null)
                    hdrPrimaryField = typeof(PostProcessor).GetField("Primary", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                var primary = hdrPrimaryField != null ? hdrPrimaryField.GetValue(hdr) as GpuTexture : null;
                if (primary != null) primary.Clear(context, new SharpDX.Color4(bgR / 255.0f, bgG / 255.0f, bgB / 255.0f, 0.0f));
            }
            catch { }
        }

        // ---------- mouse (UI thread) ----------

        void OnMouseDown(object sender, MouseEventArgs e)
        {
            if (captureJob != null) return;
            mouseX = e.X;
            mouseY = e.Y;
            if (flyMode)
            {
                if (e.Button == MouseButtons.Left)
                {
                    // Click to leave the free camera and keep the exact viewpoint.
                    try { flyExitCursor = PointToScreen(new System.Drawing.Point(e.X, e.Y)); } catch { }
                    ExitFly(true);
                }
                return;
            }
            if (e.Button == MouseButtons.Left) lButton = true;
            if (e.Button == MouseButtons.Right) rButton = true;
        }

        void OnMouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) lButton = false;
            if (e.Button == MouseButtons.Right) rButton = false;
        }

        void OnMouseMove(object sender, MouseEventArgs e)
        {
            if (captureJob != null) return;
            int dx = e.X - mouseX;
            int dy = e.Y - mouseY;

            if (flyMode)
            {
                // Look around with the mouse; keep it centred so there is no edge to hit.
                if (flySkipMove) flySkipMove = false;
                else if (dx != 0 || dy != 0)
                {
                    ExitOrtho();
                    camera.MouseRotate(dx, dy);
                }
                var centre = new System.Drawing.Point(ClientSize.Width / 2, ClientSize.Height / 2);
                try { Cursor.Position = PointToScreen(centre); } catch { }
                mouseX = centre.X;
                mouseY = centre.Y;
                return;
            }

            if (sceneReady)
            {
                if (lButton && (ModifierKeys & Keys.Shift) == Keys.Shift)
                {
                    // shift + left mouse: move the view up / down / left / right (the model follows the mouse)
                    Vector3 bx, by, bz;
                    if (TryGetViewBasis(out bx, out by, out bz))
                    {
                        float k = ortho
                            ? orthoSize / Math.Max(1, ClientSize.Height)
                            : 2.0f * camera.CurrentDistance * (float)Math.Tan(Math.Max(0.1f, camera.FieldOfView) * 0.5f) / Math.Max(1, ClientSize.Height);
                        camEntity.Position = camEntity.Position - bx * (dx * k) + by * (dy * k);
                    }
                }
                else if (lButton)
                {
                    ExitOrtho();                                          // turning the view: back to perspective
                    camera.MouseRotate(dx, dy);                           // rotate the model
                }
                if (rButton)                                              // move the light
                {
                    renderer.lightdirx += dx * camera.Sensitivity;
                    renderer.lightdiry += dy * camera.Sensitivity;
                }
            }

            mouseX = e.X;
            mouseY = e.Y;
        }
    }
}
