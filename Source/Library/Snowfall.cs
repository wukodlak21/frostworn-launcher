using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Oracle_Lite.Library
{
    /// <summary>
    /// Launcher 2.0: light falling snow. Each layer is a 600x600 transparent tile that
    /// scrolls down (seamless loop) and sways a little sideways. Animations run at
    /// 30 frames per second to keep the CPU cost low.
    /// </summary>
    internal static class Snowfall
    {
        private const double Tile = 600;
        private const int FramesPerSecond = 30;

        /// <param name="host">Grid that receives the layer (fills the whole grid).</param>
        /// <param name="tileName">File in Resources/frostworn (snow_far.png, ...).</param>
        /// <param name="opacity">Layer opacity (mockup: far .4, mid .45, near .3).</param>
        /// <param name="fallSeconds">Seconds to fall one tile height (mockup: 70 / 40 / 24).</param>
        /// <param name="swaySeconds">Seconds for one sideways sway (mockup: 9 / 7 / 5).</param>
        public static void AddLayer(Grid host, string tileName, double opacity, double fallSeconds, double swaySeconds)
        {
            var image = new BitmapImage(new Uri("pack://application:,,,/FrostwornLauncher;component/Resources/frostworn/" + tileName));
            image.Freeze();

            var brush = new ImageBrush(image)
            {
                TileMode = TileMode.Tile,
                Stretch = Stretch.None,
                ViewportUnits = BrushMappingMode.Absolute,
                Viewport = new Rect(0, 0, Tile, Tile),
                AlignmentX = AlignmentX.Left,
                AlignmentY = AlignmentY.Top,
            };

            var sway = new TranslateTransform();
            var layer = new Rectangle
            {
                Fill = brush,
                Opacity = opacity,
                IsHitTestVisible = false,
                Margin = new Thickness(-40, 0, -40, 0),
                RenderTransform = sway,
            };
            host.Children.Add(layer);

            var fall = new RectAnimation(new Rect(0, 0, Tile, Tile), new Rect(0, Tile, Tile, Tile),
                                         new Duration(TimeSpan.FromSeconds(fallSeconds)))
            {
                RepeatBehavior = RepeatBehavior.Forever,
            };
            Timeline.SetDesiredFrameRate(fall, FramesPerSecond);
            brush.BeginAnimation(TileBrush.ViewportProperty, fall);

            var side = new DoubleAnimation(-18, 18, new Duration(TimeSpan.FromSeconds(swaySeconds)))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            };
            Timeline.SetDesiredFrameRate(side, FramesPerSecond);
            sway.BeginAnimation(TranslateTransform.XProperty, side);
        }
    }
}
