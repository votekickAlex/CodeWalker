using System;
using System.Drawing;

namespace PropViewer
{
    /// <summary>
    /// One render of a prop into an image file. The render thread of the preview fills the frames,
    /// RenderComposer turns them into the picture. [RENDER] feature: everything about it lives in
    /// RenderJob.cs, RenderComposer.cs, FrameReader.cs, RenderSettingsForm.cs and the parts of
    /// PreviewForm.cs / MainForm.cs marked "[RENDER]".
    /// </summary>
    internal class RenderJob
    {
        // what to render
        public int W, H;
        public bool Hdr;                 // render the model with HDR
        public bool Transparent;         // transparent background (otherwise the background color)
        public bool Trim;                // cut off the empty edges
        public Color Background;
        public string Folder;
        public string PropName;
        public string ViewName;          // front, back, left, right, top, bottom; null = free view

        // progress (render thread)
        public volatile int Stage;       // 0 = waiting for the new size, 1 = rendering the passes, 2 = finished
        public int Pass, Settle, Wait;
        public byte[][] Frames = new byte[3][];     // RGBA of every pass
        public volatile bool Done;
        public string Error;

        // steps of the render (kept in memory, helps to find the reason of an error)
        public readonly System.Text.StringBuilder Log = new System.Text.StringBuilder();
        public readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
        public void Add(string text)
        {
            lock (Log) Log.AppendLine("  [" + Clock.ElapsedMilliseconds.ToString().PadLeft(6) + " ms] " + text);
        }

        // what is restored afterwards
        public bool SavedHdr;
        public int SavedR, SavedG, SavedB;
        public SharpDX.Vector3 CamPos;
        public float CamTargetDist, CamCurrentDist;
        public bool WasOrtho;
        public float OrthoSize, OrthoDist, OrthoRad;

        // HDR: frame with the model + black + white; without HDR: black + white
        public int PassCount { get { return Hdr ? 3 : 2; } }
    }
}
