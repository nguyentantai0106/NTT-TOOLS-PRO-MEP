using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TaiRevitAddin.Core
{
    public static class RibbonIconFactory
    {
        public static ImageSource CreateIcon(string glyph, string theme, int size)
        {
            try
            {
                DrawingVisual visual = new DrawingVisual();
                using (DrawingContext dc = visual.RenderOpen())
                {
                    Color top, bot;
                    switch (theme?.ToUpperInvariant())
                    {
                        case "ON":
                        case "BRIDGE":
                            top = Color.FromRgb(16, 185, 129); // Emerald
                            bot = Color.FromRgb(4, 120, 87);
                            break;
                        case "OFF":
                            top = Color.FromRgb(239, 68, 68);  // Red
                            bot = Color.FromRgb(185, 28, 28);
                            break;
                        case "MEP":
                            top = Color.FromRgb(14, 165, 233); // Cyan
                            bot = Color.FromRgb(3, 105, 161);
                            break;
                        case "EDIT":
                            top = Color.FromRgb(139, 92, 246); // Violet
                            bot = Color.FromRgb(109, 40, 217);
                            break;
                        case "BOQ":
                            top = Color.FromRgb(245, 158, 11); // Amber
                            bot = Color.FromRgb(180, 83, 9);
                            break;
                        default:
                            top = Color.FromRgb(20, 184, 166); // Teal
                            bot = Color.FromRgb(15, 118, 110);
                            break;
                    }

                    var bg = new LinearGradientBrush(top, bot, new Point(0, 0), new Point(0, 1));
                    double corner = size >= 32 ? 6.0 : 3.0;
                    dc.DrawRoundedRectangle(bg, null, new Rect(0, 0, size, size), corner, corner);

                    var pen = new Pen(new SolidColorBrush(Color.FromArgb(100, 255, 255, 255)), 0.9);
                    dc.DrawRoundedRectangle(null, pen, new Rect(0.5, 0.5, size - 1.0, size - 1.0), corner - 1.0, corner - 1.0);

                    double fontSize = size >= 32 ? (glyph.Length > 3 ? 8.5 : glyph.Length == 3 ? 10.0 : 12.0) : 6.5;
                    var ft = new FormattedText(
                        glyph,
                        CultureInfo.InvariantCulture,
                        FlowDirection.LeftToRight,
                        new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                        fontSize,
                        Brushes.White,
                        1.0);

                    dc.DrawText(ft, new Point((size - ft.Width) / 2.0, (size - ft.Height) / 2.0));
                }

                var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(visual);
                rtb.Freeze();
                return rtb;
            }
            catch
            {
                return null;
            }
        }
    }
}
