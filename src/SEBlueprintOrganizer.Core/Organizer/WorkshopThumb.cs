using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;

namespace SEBlueprintOrganizer.Core
{
    public class WorkshopThumbResult
    {
        public string Source, Output;
        public int Width, Height, Quality, SourceWidth, SourceHeight;
        public long Bytes;
        public bool Written;
        public SnapshotInfo Snapshot;
        public string Message;
    }

    /// <summary>
    /// Workshop export: a JPG under 2 MB (the Steam Workshop preview limit) made from the blueprint's thumb.png, at the highest
    /// resolution that fits. Quality starts at 90 and steps down to 60; if the full size still does not fit at 60, the picture is
    /// scaled down (5 % steps) and the quality steps start again at 90. thumb.png itself is never changed.
    /// </summary>
    public static class WorkshopThumb
    {
        public const long Limit = 2L * 1024 * 1024;
        public const string DefaultFileName = "thumb-workshop.jpg";

        static ImageCodecInfo JpegCodec()
        {
            return ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
        }

        static byte[] Encode(Image src, int w, int h, int quality)
        {
            using (var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Black); // transparent PNG areas become black
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.SmoothingMode = SmoothingMode.HighQuality;
                    using (var attr = new ImageAttributes())
                    {
                        attr.SetWrapMode(WrapMode.TileFlipXY);
                        g.DrawImage(src, new Rectangle(0, 0, w, h), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, attr);
                    }
                }
                using (var ep = new EncoderParameters(1))
                using (var ms = new MemoryStream())
                {
                    ep.Param[0] = new EncoderParameter(Encoder.Quality, (long)quality);
                    bmp.Save(ms, JpegCodec(), ep);
                    return ms.ToArray();
                }
            }
        }

        /// <summary>Finds the best JPG under <paramref name="limit"/> bytes. Does not write anything.</summary>
        public static byte[] Make(byte[] picture, long limit, out int width, out int height, out int quality)
        {
            using (var ms = new MemoryStream(picture))
            using (var src = Image.FromStream(ms))
            {
                for (double scale = 1.0; scale >= 0.05; scale -= 0.05)
                {
                    int w = Math.Max(1, (int)Math.Round(src.Width * scale)), h = Math.Max(1, (int)Math.Round(src.Height * scale));
                    for (int q = 90; q >= 60; q -= 5)
                    {
                        var bytes = Encode(src, w, h, q);
                        if (bytes.Length < limit) { width = w; height = h; quality = q; return bytes; }
                    }
                }
            }
            throw new InvalidOperationException("could not get the picture under " + BlueprintIndex.FormatBytes(limit) + " even at 5 % size");
        }

        static bool IsInside(string file, string dir)
        {
            var d = Path.GetFullPath(dir).TrimEnd('\\', '/') + "\\";
            return Path.GetFullPath(file).StartsWith(d, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Writes the Workshop JPG for a blueprint. Source: <paramref name="source"/> or the blueprint's thumb.png.
        /// Output: <paramref name="output"/> or thumb-workshop.jpg in the blueprint folder. Refuses to overwrite thumb.png.
        /// </summary>
        public static WorkshopThumbResult Export(string dir, string source = null, string output = null, long limit = Limit, HistoryStore history = null)
        {
            var r = new WorkshopThumbResult { Source = source ?? Thumbs.PathIn(dir) };
            if (!File.Exists(r.Source)) { r.Message = source == null ? "no thumb.png in " + dir : "picture not found: " + source; return r; }
            r.Output = Path.GetFullPath(output ?? Path.Combine(dir, DefaultFileName));
            if (string.Equals(r.Output, Path.GetFullPath(Thumbs.PathIn(dir)), StringComparison.OrdinalIgnoreCase) || string.Equals(r.Output, Path.GetFullPath(Path.Combine(dir, "bp.sbc")), StringComparison.OrdinalIgnoreCase))
            { r.Message = "the Preview JPG cannot replace " + Path.GetFileName(r.Output); return r; }
            try
            {
                int w, h, q;
                var picture = File.ReadAllBytes(r.Source);
                using (var ms = new MemoryStream(picture)) using (var img = Image.FromStream(ms)) { r.SourceWidth = img.Width; r.SourceHeight = img.Height; }
                var jpg = Make(picture, limit, out w, out h, out q);
                // writing into the blueprint folder changes the blueprint: snapshot first
                if (history != null && IsInside(r.Output, dir)) r.Snapshot = history.Snapshot(dir, "Before preview JPG");
                var tmp = r.Output + ".bpo-tmp";
                File.WriteAllBytes(tmp, jpg);
                if (File.Exists(r.Output)) File.Delete(r.Output);
                File.Move(tmp, r.Output);
                r.Width = w; r.Height = h; r.Quality = q; r.Bytes = jpg.Length; r.Written = true;
                r.Message = "Preview JPG " + r.Output + ": " + w + "x" + h + " (source " + r.SourceWidth + "x" + r.SourceHeight + "), quality " + q + ", " + BlueprintIndex.FormatBytes(jpg.Length);
                Log.Info(Path.GetFileName(dir.TrimEnd('\\', '/')) + ": " + r.Message);
            }
            catch (Exception ex) { r.Message = "Preview JPG failed: " + ex.Message; }
            return r;
        }
    }
}
