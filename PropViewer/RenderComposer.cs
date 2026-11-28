using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

namespace PropViewer
{
    /// <summary>Turns the frames of a RenderJob into the picture and saves it as a png. [RENDER]</summary>
    internal static class RenderComposer
    {
        static string Safe(string name)
        {
            foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return name;
        }

        // prop_render_front.png for a named view, prop_render_1.png (2, 3, ...) for a free view. Nothing is overwritten.
        public static string BuildPath(string folder, string propName, string viewName)
        {
            var safe = Safe(propName);
            if (viewName != null)
            {
                var p = Path.Combine(folder, safe + "_render_" + viewName + ".png");
                for (int k = 2; File.Exists(p); k++)
                    p = Path.Combine(folder, safe + "_render_" + viewName + "_" + k + ".png");
                return p;
            }
            int n = 1;
            while (File.Exists(Path.Combine(folder, safe + "_render_" + n + ".png"))) n++;
            return Path.Combine(folder, safe + "_render_" + n + ".png");
        }

        // Composes the picture, saves it and returns the path of the file (outW / outH: size of the picture)
        public static string Save(RenderJob job, out int outW, out int outH)
        {
            Directory.CreateDirectory(job.Folder);
            var path = BuildPath(job.Folder, job.PropName, job.ViewName);
            using (var bmp = Compose(job))
            {
                outW = bmp.Width;
                outH = bmp.Height;
                bmp.Save(path, ImageFormat.Png);
            }
            return path;
        }

        // The model is drawn on black and on white (without HDR): that gives the exact transparency of every pixel,
        // also at the edges and for glass. With HDR the colors come from the HDR frame, with the HDR background taken away.
        static Bitmap Compose(RenderJob job)
        {
            int w = job.W, h = job.H, n = w * h;
            byte[] black = job.Hdr ? job.Frames[1] : job.Frames[0];
            byte[] white = job.Hdr ? job.Frames[2] : job.Frames[1];
            byte[] hdr = job.Hdr ? job.Frames[0] : null;
            if (black == null || white == null || (job.Hdr && hdr == null)) throw new Exception("A frame is missing.");

            var alpha = new float[n];
            for (int i = 0; i < n; i++)
            {
                int o = i * 4;
                int diff = (white[o] - black[o]) + (white[o + 1] - black[o + 1]) + (white[o + 2] - black[o + 2]);
                float a = 1.0f - diff / (3.0f * 255.0f);
                alpha[i] = a < 0.0f ? 0.0f : (a > 1.0f ? 1.0f : a);
            }

            // color of the background in the HDR frame (it is the same for all pixels that are not covered)
            float bgR = job.Background.R, bgG = job.Background.G, bgB = job.Background.B;
            if (job.Hdr)
            {
                double sr = 0, sg = 0, sb = 0;
                long cnt = 0;
                for (int i = 0; i < n; i++)
                {
                    if (alpha[i] > 0.004f) continue;
                    int o = i * 4;
                    sr += hdr[o]; sg += hdr[o + 1]; sb += hdr[o + 2];
                    cnt++;
                }
                if (cnt > 0) { bgR = (float)(sr / cnt); bgG = (float)(sg / cnt); bgB = (float)(sb / cnt); }
            }

            float kr = job.Background.R, kg = job.Background.G, kb = job.Background.B;     // exact background color for the picture with a background

            // bounds of what is drawn (for trimming)
            int minX = w, minY = h, maxX = -1, maxY = -1;

            var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                var buf = new byte[Math.Abs(data.Stride) * h];
                for (int y = 0; y < h; y++)
                {
                    for (int x = 0; x < w; x++)
                    {
                        int i = y * w + x;
                        int o = i * 4;
                        float a = alpha[i];
                        float r, g, b;
                        if (a < 0.004f) { r = 0; g = 0; b = 0; a = 0; }
                        else
                        {
                            if (job.Hdr)
                            {
                                r = (hdr[o] - (1.0f - a) * bgR) / a;
                                g = (hdr[o + 1] - (1.0f - a) * bgG) / a;
                                b = (hdr[o + 2] - (1.0f - a) * bgB) / a;
                            }
                            else
                            {
                                r = black[o] / a;
                                g = black[o + 1] / a;
                                b = black[o + 2] / a;
                            }
                            r = r < 0 ? 0 : (r > 255 ? 255 : r);
                            g = g < 0 ? 0 : (g > 255 ? 255 : g);
                            b = b < 0 ? 0 : (b > 255 ? 255 : b);
                        }

                        if (a > 0.0f)
                        {
                            if (x < minX) minX = x;
                            if (x > maxX) maxX = x;
                            if (y < minY) minY = y;
                            if (y > maxY) maxY = y;
                        }

                        int p = y * data.Stride + x * 4;
                        if (job.Transparent)
                        {
                            buf[p] = (byte)(b + 0.5f);
                            buf[p + 1] = (byte)(g + 0.5f);
                            buf[p + 2] = (byte)(r + 0.5f);
                            buf[p + 3] = (byte)(a * 255.0f + 0.5f);
                        }
                        else
                        {
                            buf[p] = (byte)(b * a + kb * (1.0f - a) + 0.5f);
                            buf[p + 1] = (byte)(g * a + kg * (1.0f - a) + 0.5f);
                            buf[p + 2] = (byte)(r * a + kr * (1.0f - a) + 0.5f);
                            buf[p + 3] = 255;
                        }
                    }
                }
                System.Runtime.InteropServices.Marshal.Copy(buf, 0, data.Scan0, buf.Length);
            }
            finally { bmp.UnlockBits(data); }

            if (job.Trim && maxX >= minX && maxY >= minY)
            {
                var crop = new Rectangle(minX, minY, maxX - minX + 1, maxY - minY + 1);
                var cut = bmp.Clone(crop, PixelFormat.Format32bppArgb);
                bmp.Dispose();
                return cut;
            }
            return bmp;
        }
    }
}
