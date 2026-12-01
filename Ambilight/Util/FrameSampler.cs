using System;
using System.Drawing;
using System.Drawing.Imaging;

namespace Ambilight.Util
{
    /// <summary>
    /// Downscales a captured frame once into a small colour buffer (box filter = average colour of
    /// each area), from which every device then reads its own grid. Replaces the previous
    /// "resize the whole screenshot + GetPixel" per device and per frame.
    /// </summary>
    public sealed class FrameSampler
    {
        /// <summary>Size of the intermediate buffer, chosen to divide most device grids evenly.</summary>
        public const int Columns = 168;       // 24*7, 8*21, 7*24, 4*42
        public const int Rows = 72;           // 9*8, 8*9, 6*12, 4*18

        private readonly long[] _sumR = new long[Columns * Rows];
        private readonly long[] _sumG = new long[Columns * Rows];
        private readonly long[] _sumB = new long[Columns * Rows];
        private readonly int[] _count = new int[Columns * Rows];

        // Average colour of each buffer cell
        private readonly int[] _r = new int[Columns * Rows];
        private readonly int[] _g = new int[Columns * Rows];
        private readonly int[] _b = new int[Columns * Rows];

        private int[] _columnOfX = Array.Empty<int>();
        private int _sourceWidth;

        /// <summary>
        /// Loads a 32 bpp frame (BGRA, as produced by the desktop duplication) into the buffer.
        /// Called from the capture thread; the devices read the buffer right after, on the same thread.
        /// </summary>
        public unsafe void Load(Bitmap frame)
        {
            int width = frame.Width;
            int height = frame.Height;

            if (width != _sourceWidth)
            {
                _sourceWidth = width;
                _columnOfX = new int[width];
                for (int x = 0; x < width; x++) _columnOfX[x] = (int)((long)x * Columns / width);
            }

            Array.Clear(_sumR, 0, _sumR.Length);
            Array.Clear(_sumG, 0, _sumG.Length);
            Array.Clear(_sumB, 0, _sumB.Length);
            Array.Clear(_count, 0, _count.Length);

            BitmapData data = frame.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            try
            {
                // On large frames every second pixel/line is plenty for an average colour;
                // small frames (GPU-downscaled) are read entirely so that every buffer cell gets pixels
                int step = width >= 4 * Columns && height >= 4 * Rows ? 2 : 1;
                for (int y = 0; y < height; y += step)
                {
                    int rowBase = (int)((long)y * Rows / height) * Columns;
                    byte* p = (byte*)data.Scan0 + (long)y * data.Stride;
                    for (int x = 0; x < width; x += step, p += 4 * step)
                    {
                        int cell = rowBase + _columnOfX[x];
                        _sumB[cell] += p[0];
                        _sumG[cell] += p[1];
                        _sumR[cell] += p[2];
                        _count[cell]++;
                    }
                }
            }
            finally
            {
                frame.UnlockBits(data);
            }

            for (int i = 0; i < _count.Length; i++)
            {
                int n = Math.Max(1, _count[i]);
                _r[i] = (int)(_sumR[i] / n);
                _g[i] = (int)(_sumG[i] / n);
                _b[i] = (int)(_sumB[i] / n);
            }
        }

        /// <summary>
        /// Average colours of the screen split into columns x rows areas, as a [row, column] array.
        /// </summary>
        /// <param name="saturation">1 = unchanged, 0 = grey, &gt; 1 = more saturated.</param>
        /// <param name="keepWidth">
        /// Fraction of the screen width to use, centred (ultrawide modes keep the 16:9 centre:
        /// 16/21 for 21:9, 0.5 for 32:9). 1 = whole screen.
        /// </param>
        public Color[,] Grid(int columns, int rows, float saturation, double keepWidth = 1.0)
        {
            keepWidth = Math.Clamp(keepWidth, 0.1, 1.0);
            double left = Columns * (1.0 - keepWidth) / 2.0;
            double right = Columns - left;

            var grid = new Color[rows, columns];
            for (int r = 0; r < rows; r++)
            {
                int y0 = r * Rows / rows;
                int y1 = Math.Max(y0 + 1, (r + 1) * Rows / rows);
                for (int c = 0; c < columns; c++)
                {
                    int x0 = (int)(left + (right - left) * c / columns);
                    int x1 = Math.Max(x0 + 1, (int)(left + (right - left) * (c + 1) / columns));

                    long sr = 0, sg = 0, sb = 0;
                    int n = 0;
                    for (int y = y0; y < y1; y++)
                    {
                        int row = y * Columns;
                        for (int x = x0; x < x1; x++)
                        {
                            sr += _r[row + x];
                            sg += _g[row + x];
                            sb += _b[row + x];
                            n++;
                        }
                    }
                    grid[r, c] = Saturate((int)(sr / n), (int)(sg / n), (int)(sb / n), saturation);
                }
            }
            return grid;
        }

        /// <summary>Same colour matrix as the former GDI+ ApplySaturation (luminance weights 0.3086/0.6094/0.0820).</summary>
        private static Color Saturate(int r, int g, int b, float s)
        {
            if (s == 1f) return Color.FromArgb(r, g, b);
            float grey = (1f - s) * (0.3086f * r + 0.6094f * g + 0.0820f * b);
            return Color.FromArgb(Clamp(grey + s * r), Clamp(grey + s * g), Clamp(grey + s * b));
        }

        private static int Clamp(float v) => v <= 0 ? 0 : v >= 255 ? 255 : (int)(v + 0.5f);
    }
}
