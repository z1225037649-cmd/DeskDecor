using System;

namespace DeskDecor
{
    // Pixel sizes of one desktop entry and its grid cell at a monitor DPI. Values
    // are defined at 96 DPI and scaled as a whole, so the default 24 px icon with a
    // single-line label keeps the original 76x66 tile, 82x76 pitch and rounding.
    internal struct TileMetrics
    {
        private const int LabelLineHeight = 16;
        private readonly int _dpi;
        private readonly int _icon;
        private readonly int _labelMode;
        private readonly int _tileWidth;
        private readonly int _tileHeight;
        private readonly int _labelHeight;

        private TileMetrics(int dpi, int icon, int labelMode)
        {
            _dpi = dpi;
            _icon = icon;
            _labelMode = labelMode;
            if (labelMode == LabelModes.Hidden)
            {
                _tileWidth = icon + 24;
                _tileHeight = icon + 14;
                _labelHeight = 0;
            }
            else
            {
                _labelHeight = labelMode == LabelModes.TwoLines ? 21 + LabelLineHeight : 21;
                _tileWidth = 76;
                _tileHeight = Math.Max(66, LabelTopLogical(icon) + _labelHeight + 1);
            }
        }

        public static TileMetrics For(int dpi, int iconSize, int labelMode)
        {
            int icon = Math.Max(AppSettings.MinimumIconSize, Math.Min(AppSettings.MaximumIconSize, iconSize <= 0 ? 24 : iconSize));
            if (labelMode < LabelModes.SingleLine || labelMode > LabelModes.Hidden) labelMode = LabelModes.SingleLine;
            return new TileMetrics(dpi, icon, labelMode);
        }

        public static TileMetrics For(int dpi, AppSettings settings)
        {
            return settings == null ? For(dpi, 24, LabelModes.SingleLine) : For(dpi, settings.IconSize, settings.LabelMode);
        }

        private static int LabelTopLogical(int icon) { return Math.Max(37, icon + 12); }
        private int Scale(int value) { return MonitorDpi.Scale(value, _dpi); }

        public int LabelMode { get { return _labelMode; } }
        public bool ShowsLabel { get { return _labelMode != LabelModes.Hidden; } }
        public bool WrapsLabel { get { return _labelMode == LabelModes.TwoLines; } }
        public int TileWidth { get { return Scale(_tileWidth); } }
        public int TileHeight { get { return Scale(_tileHeight); } }
        public int ColumnPitch { get { return Scale(_tileWidth + 6); } }
        public int RowPitch { get { return Scale(_tileHeight + 10); } }
        public int IconPixels { get { return Scale(_icon); } }
        public int IconTop
        {
            get { return _labelMode == LabelModes.Hidden ? (TileHeight - IconPixels) / 2 : Scale(6); }
        }
        // Matches the original pixel rule: max(37, icon + 12) evaluated after scaling.
        public int LabelTop { get { return Math.Max(Scale(37), IconPixels + Scale(12)); } }
        public int LabelHeight { get { return Scale(_labelHeight); } }
        public int GroupPadding { get { return Scale(18); } }
        public int HeaderHeight { get { return Scale(34); } }
    }
}
