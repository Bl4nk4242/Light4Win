using System;
using System.Collections.Generic;
using System.Drawing;
using Ambilight.Chroma;
using Ambilight.GUI;
using Ambilight.Util;

namespace Ambilight.Logic
{
    public interface IDeviceLogic
    {
        void Process(FrameSampler frame);
    }

    /// <summary>
    /// Keyboard: uses the Chroma SDK v4 extended 8x24 grid (Keyboard::v2, CHROMA_CUSTOM2) when enabled,
    /// the legacy 6x22 grid otherwise.
    /// </summary>
    internal class KeyboardLogic : IDeviceLogic
    {
        private readonly TraySettings _settings;
        private readonly ChromaSdk _chroma;

        public KeyboardLogic(TraySettings settings, ChromaSdk chroma)
        {
            _settings = settings;
            _chroma = chroma;
        }

        public void Process(FrameSampler frame)
        {
            bool extended = _settings.ExtendedLayoutsEnabled && !_chroma.KeyboardExtendedUnsupported;
            int maxRows = extended ? ChromaLayout.KeyboardExtendedRows : ChromaLayout.KeyboardRows;
            int maxCols = extended ? ChromaLayout.KeyboardExtendedColumns : ChromaLayout.KeyboardColumns;
            int width = Math.Max(1, Math.Min(_settings.GetKeyboardWidth(extended), maxCols));
            int height = Math.Max(1, Math.Min(_settings.GetKeyboardHeight(extended), maxRows));

            Color[,] map = frame.Grid(width, height, _settings.Saturation, _settings.UltrawideKeepWidth);
            var grid = new Color[maxRows, maxCols];
            for (int r = 0; r < height; r++)
                for (int c = 0; c < width; c++)
                    grid[r, c] = _settings.AmbiModeEnabled ? map[height - 1, c] : map[r, c];

            _chroma.SetKeyboard(grid, extended);
        }
    }

    /// <summary>Mouse: 9x7 grid (CHROMA_CUSTOM2).</summary>
    internal class MouseLogic : IDeviceLogic
    {
        private readonly TraySettings _settings;
        private readonly ChromaSdk _chroma;

        public MouseLogic(TraySettings settings, ChromaSdk chroma)
        {
            _settings = settings;
            _chroma = chroma;
        }

        public void Process(FrameSampler frame)
        {
            Color[,] map = frame.Grid(ChromaLayout.MouseColumns, ChromaLayout.MouseRows, _settings.Saturation);
            if (_settings.AmbiModeEnabled)
            {
                Color bottomRight = map[ChromaLayout.MouseRows - 1, ChromaLayout.MouseColumns - 1];
                for (int r = 0; r < ChromaLayout.MouseRows; r++)
                    for (int c = 0; c < ChromaLayout.MouseColumns; c++)
                        map[r, c] = bottomRight;
            }
            _chroma.SetMouse(map);
        }
    }

    /// <summary>
    /// Mousepad: 20 LEDs (Mousepad::v2, e.g. Firefly V2) or 15 LEDs (legacy).
    /// The LEDs run along the border of the pad: right side top to bottom, bottom right to left,
    /// left side bottom to top. Each LED takes the colour of the matching point of the screen border.
    /// </summary>
    internal class MousePadLogic : IDeviceLogic
    {
        private const int SampleColumns = 8;
        private const int SampleRows = 8;

        private static readonly Point[] Path = BuildBorderPath();

        private readonly TraySettings _settings;
        private readonly ChromaSdk _chroma;

        public MousePadLogic(TraySettings settings, ChromaSdk chroma)
        {
            _settings = settings;
            _chroma = chroma;
        }

        public void Process(FrameSampler frame)
        {
            bool extended = _settings.ExtendedLayoutsEnabled && !_chroma.MousepadExtendedUnsupported;
            int ledCount = extended ? ChromaLayout.MousepadExtendedLeds : ChromaLayout.MousepadLeds;

            Color[,] map = frame.Grid(SampleColumns, SampleRows, _settings.Saturation);
            var leds = new Color[ledCount];
            for (int i = 0; i < ledCount; i++)
            {
                Point p = Path[(int)Math.Round(i * (Path.Length - 1) / (double)(ledCount - 1))];
                // "Real" ambilight mode: only the bottom edge of the screen is used
                int row = _settings.AmbiModeEnabled ? SampleRows - 1 : p.Y;
                leds[i] = map[row, p.X];
            }
            _chroma.SetMousepad(leds);
        }

        private static Point[] BuildBorderPath()
        {
            var points = new List<Point>();
            for (int y = 0; y < SampleRows; y++) points.Add(new Point(SampleColumns - 1, y));      // right, top -> bottom
            for (int x = SampleColumns - 2; x >= 0; x--) points.Add(new Point(x, SampleRows - 1)); // bottom, right -> left
            for (int y = SampleRows - 2; y >= 0; y--) points.Add(new Point(0, y));                 // left, bottom -> top
            return points.ToArray();
        }
    }

    /// <summary>Headset: 5 LEDs (CHROMA_CUSTOM), the screen split in 5 columns.</summary>
    internal class HeadsetLogic : IDeviceLogic
    {
        private const int SampleRows = 4;

        private readonly TraySettings _settings;
        private readonly ChromaSdk _chroma;

        public HeadsetLogic(TraySettings settings, ChromaSdk chroma)
        {
            _settings = settings;
            _chroma = chroma;
        }

        public void Process(FrameSampler frame)
        {
            Color[,] map = frame.Grid(ChromaLayout.HeadsetLeds, SampleRows, _settings.Saturation);
            var leds = new Color[ChromaLayout.HeadsetLeds];
            for (int i = 0; i < leds.Length; i++)
            {
                leds[i] = _settings.AmbiModeEnabled ? map[SampleRows - 1, i] : AverageColumn(map, i);
            }
            _chroma.SetHeadset(leds);
        }

        private static Color AverageColumn(Color[,] map, int column)
        {
            int r = 0, g = 0, b = 0;
            for (int y = 0; y < SampleRows; y++)
            {
                r += map[y, column].R;
                g += map[y, column].G;
                b += map[y, column].B;
            }
            return Color.FromArgb(r / SampleRows, g / SampleRows, b / SampleRows);
        }
    }

    /// <summary>Keypad: 4x5 grid (CHROMA_CUSTOM).</summary>
    internal class KeypadLogic : IDeviceLogic
    {
        private readonly TraySettings _settings;
        private readonly ChromaSdk _chroma;

        public KeypadLogic(TraySettings settings, ChromaSdk chroma)
        {
            _settings = settings;
            _chroma = chroma;
        }

        public void Process(FrameSampler frame)
        {
            Color[,] map = frame.Grid(ChromaLayout.KeypadColumns, ChromaLayout.KeypadRows,
                _settings.Saturation, _settings.UltrawideKeepWidth);
            if (_settings.AmbiModeEnabled)
            {
                for (int r = 0; r < ChromaLayout.KeypadRows - 1; r++)
                    for (int c = 0; c < ChromaLayout.KeypadColumns; c++)
                        map[r, c] = map[ChromaLayout.KeypadRows - 1, c];
            }
            _chroma.SetKeypad(map);
        }
    }

    /// <summary>ChromaLink: LED 0 = average colour of the screen, LEDs 1-4 = the screen split in 4 columns.</summary>
    internal class LinkLogic : IDeviceLogic
    {
        private readonly TraySettings _settings;
        private readonly ChromaSdk _chroma;

        public LinkLogic(TraySettings settings, ChromaSdk chroma)
        {
            _settings = settings;
            _chroma = chroma;
        }

        public void Process(FrameSampler frame)
        {
            int strip = ChromaLayout.ChromaLinkLeds - 1;
            Color[,] map = frame.Grid(strip, 1, _settings.Saturation);
            Color[,] average = frame.Grid(1, 1, _settings.Saturation);

            var leds = new Color[ChromaLayout.ChromaLinkLeds];
            leds[0] = average[0, 0];
            for (int i = 0; i < strip; i++) leds[i + 1] = map[0, i];
            _chroma.SetChromaLink(leds);
        }
    }
}
