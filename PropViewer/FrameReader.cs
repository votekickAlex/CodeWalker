using CodeWalker.Rendering;
using SharpDX;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using System;

namespace PropViewer
{
    /// <summary>Reads the finished frame (the back buffer of the 3D surface) into a byte array. [RENDER]</summary>
    internal static class FrameReader
    {
        // RGBA, top row first, W * H * 4 bytes
        public static byte[] Read(DXManager dx, DeviceContext context)
        {
            var dev = dx.device;
            var bb = dx.backbuffer;
            var d = bb.Description;
            int w = d.Width, h = d.Height;

            Texture2D source = bb;
            Texture2D resolved = null;
            try
            {
                if (d.SampleDescription.Count > 1)
                {
                    // the surface is multisampled: resolve it into a normal texture first
                    resolved = new Texture2D(dev, new Texture2DDescription
                    {
                        Width = w,
                        Height = h,
                        MipLevels = 1,
                        ArraySize = 1,
                        Format = d.Format,
                        SampleDescription = new SampleDescription(1, 0),
                        Usage = ResourceUsage.Default,
                        BindFlags = BindFlags.ShaderResource,
                        CpuAccessFlags = CpuAccessFlags.None,
                        OptionFlags = ResourceOptionFlags.None
                    });
                    context.ResolveSubresource(bb, 0, resolved, 0, d.Format);
                    source = resolved;
                }

                using (var staging = new Texture2D(dev, new Texture2DDescription
                {
                    Width = w,
                    Height = h,
                    MipLevels = 1,
                    ArraySize = 1,
                    Format = d.Format,
                    SampleDescription = new SampleDescription(1, 0),
                    Usage = ResourceUsage.Staging,
                    BindFlags = BindFlags.None,
                    CpuAccessFlags = CpuAccessFlags.Read,
                    OptionFlags = ResourceOptionFlags.None
                }))
                {
                    context.CopyResource(source, staging);

                    DataStream stream;
                    var box = context.MapSubresource(staging, 0, MapMode.Read, SharpDX.Direct3D11.MapFlags.None, out stream);
                    var res = new byte[w * h * 4];
                    try
                    {
                        for (int y = 0; y < h; y++)
                        {
                            stream.Position = (long)y * box.RowPitch;
                            stream.Read(res, y * w * 4, w * 4);
                        }
                    }
                    finally
                    {
                        context.UnmapSubresource(staging, 0);
                        stream.Dispose();
                    }

                    // the surface is B8G8R8A8 on some systems: bring it to RGBA
                    if (d.Format == Format.B8G8R8A8_UNorm || d.Format == Format.B8G8R8A8_UNorm_SRgb || d.Format == Format.B8G8R8X8_UNorm)
                    {
                        for (int i = 0; i < res.Length; i += 4)
                        {
                            byte t = res[i];
                            res[i] = res[i + 2];
                            res[i + 2] = t;
                        }
                    }
                    return res;
                }
            }
            finally
            {
                if (resolved != null) resolved.Dispose();
            }
        }
    }
}
