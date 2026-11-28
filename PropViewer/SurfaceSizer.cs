using CodeWalker.Rendering;
using SharpDX.DXGI;
using System;
using System.Reflection;
using System.Threading;

namespace PropViewer
{
    /// <summary>
    /// Gives the 3D surface (swap chain) any size without changing the size of the window, because Windows does not
    /// allow a window larger than the screen. It repeats the steps of the private DXManager.Resize with a given size. [RENDER]
    /// </summary>
    internal static class SurfaceSizer
    {
        const BindingFlags NonPublic = BindingFlags.Instance | BindingFlags.NonPublic;

        // UI thread. Waits until the frame that is being drawn is finished (same lock as the renderer uses).
        public static void Resize(DXManager dx, int width, int height)
        {
            var t = typeof(DXManager);
            var sync = t.GetField("syncroot", NonPublic).GetValue(dx);
            var create = t.GetMethod("CreateRenderBuffers", NonPublic);
            if (sync == null || create == null) throw new Exception("The surface cannot be resized (the renderer has changed).");

            Monitor.Enter(sync);
            try
            {
                if (dx.targetview != null) dx.targetview.Dispose();
                if (dx.backbuffer != null) dx.backbuffer.Dispose();
                dx.swapchain.ResizeBuffers(1, width, height, Format.Unknown, SwapChainFlags.AllowModeSwitch);
                create.Invoke(dx, null);
            }
            finally
            {
                Monitor.Exit(sync);
            }
        }

        // UI thread. Back to the size of the window (this also tells the renderer, as every resize of the window does).
        public static void RestoreToWindow(DXManager dx)
        {
            var resize = typeof(DXManager).GetMethod("Resize", NonPublic);
            if (resize != null) resize.Invoke(dx, null);
        }
    }
}
