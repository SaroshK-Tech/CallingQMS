using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace EqmsKiosk
{
    /// <summary>Image loading helpers shared by the kiosk screen and the printer.</summary>
    internal static class ImageTools
    {
        /// <summary>Loads an image, keeping its alpha channel. Null when missing/invalid.</summary>
        public static Image Load(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    return null;
                }
                return Image.FromFile(path);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Loads a logo for printing: transparency is flattened onto white paper
        /// and the empty border is cropped so the artwork can fill the full paper
        /// width instead of sitting in a padded box.
        /// </summary>
        public static Image LoadTrimmed(string path, int whiteThreshold)
        {
            Image source = Load(path);
            if (source == null)
            {
                return null;
            }

            Bitmap flat = null;
            try
            {
                flat = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppArgb);
                using (Graphics graphics = Graphics.FromImage(flat))
                {
                    graphics.Clear(Color.White);
                    graphics.DrawImage(source, 0, 0, source.Width, source.Height);
                }

                Rectangle box = InkBounds(flat, whiteThreshold);
                bool fullFrame = box.Width >= flat.Width && box.Height >= flat.Height;
                if (box.Width < 8 || box.Height < 8 || fullFrame)
                {
                    source.Dispose();
                    return flat;
                }

                // A couple of pixels of breathing room keeps antialiased edges.
                box = Rectangle.Intersect(Rectangle.Inflate(box, 2, 2),
                    new Rectangle(0, 0, flat.Width, flat.Height));
                Bitmap trimmed = flat.Clone(box, PixelFormat.Format32bppArgb);
                flat.Dispose();
                source.Dispose();
                return trimmed;
            }
            catch
            {
                if (flat != null)
                {
                    flat.Dispose();
                }
                return source;
            }
        }

        /// <summary>Bounding box of every pixel darker than <paramref name="whiteThreshold"/>.</summary>
        private static Rectangle InkBounds(Bitmap bitmap, int whiteThreshold)
        {
            int width = bitmap.Width;
            int height = bitmap.Height;
            BitmapData data = bitmap.LockBits(new Rectangle(0, 0, width, height),
                ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int stride = data.Stride;
                byte[] buffer = new byte[stride * height];
                Marshal.Copy(data.Scan0, buffer, 0, buffer.Length);

                int minX = width;
                int maxX = -1;
                int minY = height;
                int maxY = -1;
                for (int y = 0; y < height; y++)
                {
                    int row = y * stride;
                    for (int x = 0; x < width; x++)
                    {
                        int i = row + x * 4;
                        if (buffer[i] < whiteThreshold || buffer[i + 1] < whiteThreshold || buffer[i + 2] < whiteThreshold)
                        {
                            if (x < minX)
                            {
                                minX = x;
                            }
                            if (x > maxX)
                            {
                                maxX = x;
                            }
                            if (y < minY)
                            {
                                minY = y;
                            }
                            if (y > maxY)
                            {
                                maxY = y;
                            }
                        }
                    }
                }

                if (maxX < 0)
                {
                    return new Rectangle(0, 0, width, height);
                }
                return Rectangle.FromLTRB(minX, minY, maxX + 1, maxY + 1);
            }
            finally
            {
                bitmap.UnlockBits(data);
            }
        }
    }
}
