using System;
using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;

namespace PotatoVN.App.PluginBase;

public partial class Plugin
{
    private sealed partial class Decoration
    {
        private FavoriteBadge? _favoriteBadge;

        private void UpdateFavoriteBadge(bool show)
        {
            if (show)
            {
                if (_favoriteBadge is not null) return;
                var badge = new FavoriteBadge(_owner, _cover);
                try
                {
                    badge.Attach();
                    _favoriteBadge = badge;
                }
                catch
                {
                    _owner.Safely("清理未挂载的收藏星芒", badge.Dispose);
                    throw;
                }
            }
            else if (_favoriteBadge is { } badge)
            {
                _favoriteBadge = null;
                badge.Dispose();
            }
        }
    }

    private sealed class FavoriteBadge : IDisposable
    {
        private readonly Plugin _owner;
        private readonly Grid _cover;
        // The fixed slot is transparent; it doesn't use a XAML or Composition fill rectangle.
        private readonly Canvas _badge = new()
        {
            IsHitTestVisible = false, Width = 24, Height = 23,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(7.5, 0, 0, 7.5)
        };
        private readonly Canvas _shadowHost = new() { IsHitTestVisible = false, Width = 24, Height = 23 };
        private readonly Spark[] _sparks;
        private ContainerVisual? _shadows;
        private bool _waitingForLayout;
        private bool _disposed;

        public FavoriteBadge(Plugin owner, Grid cover)
        {
            _owner = owner;
            _cover = cover;
            _sparks = [new Spark(0, 4.5, 16.5, 18.5), new Spark(16.75, 0.25, 6.5, 6.5)];
            _badge.Children.Add(_shadowHost);
            foreach (var spark in _sparks) _badge.Children.Add(spark.Path);
        }

        public void Attach()
        {
            _badge.Loaded += Loaded;
            _badge.Unloaded += Unloaded;
            _cover.Children.Add(_badge);
        }

        private void Loaded(object sender, RoutedEventArgs args)
        {
            if (_disposed || _waitingForLayout || _shadows is not null) return;
            _waitingForLayout = true;
            _badge.LayoutUpdated += LayoutReady;
        }

        private void LayoutReady(object? sender, object args)
        {
            if (_disposed || !_badge.IsLoaded) return;
            foreach (var spark in _sparks)
                if (spark.Path.ActualWidth <= 0 || spark.Path.ActualHeight <= 0) return;
            StopWaitingForLayout();
            // Paths already display without the shadow; a composition failure must not remove them.
            _owner.Safely("创建收藏星芒阴影", () =>
            {
                try
                {
                    var compositor = ElementCompositionPreview.GetElementVisual(_shadowHost).Compositor;
                    var shadows = _shadows = compositor.CreateContainerVisual();
                    foreach (var spark in _sparks)
                    {
                        var mask = spark.Path.GetAlphaMask();
                        if (mask is null) throw new InvalidOperationException("收藏星芒未生成 AlphaMask。");
                        AttachLayer(spark, spark.Underlay, mask, Color.FromArgb(255, 0, 0, 0), 85f / 255, 9.5f, new Vector3(0, 0.75f, 0));
                        AttachLayer(spark, spark.Glow, mask, Color.FromArgb(255, 245, 183, 0), 204f / 255, 7.5f, Vector3.Zero);
                    }
                    // Draw both underlays first so neither spark's dark halo can cover the other's golden halo.
                    foreach (var spark in _sparks) shadows.Children.InsertAtTop(spark.Underlay.Sprite!);
                    foreach (var spark in _sparks) shadows.Children.InsertAtTop(spark.Glow.Sprite!);
                    ElementCompositionPreview.SetElementChildVisual(_shadowHost, shadows);

                    void AttachLayer(Spark spark, ShadowLayer layer, CompositionBrush mask, Color color, float opacity, float blur, Vector3 offset)
                    {
                        var shadow = layer.Shadow = compositor.CreateDropShadow();
                        shadow.Mask = mask;
                        shadow.Color = color;
                        shadow.Opacity = opacity;
                        shadow.BlurRadius = blur;
                        shadow.Offset = offset;
                        var sprite = layer.Sprite = compositor.CreateSpriteVisual();
                        sprite.Size = new Vector2((float)spark.Path.ActualWidth, (float)spark.Path.ActualHeight);
                        sprite.Offset = new Vector3((float)Canvas.GetLeft(spark.Path), (float)Canvas.GetTop(spark.Path), 0);
                        // No source brush: both layers render only the path-shaped shadow.
                        sprite.Shadow = shadow;
                    }
                }
                catch
                {
                    ReleaseShadows();
                    throw;
                }
            });
        }

        private void Unloaded(object sender, RoutedEventArgs args)
        {
            StopWaitingForLayout();
            ReleaseShadows();
        }

        private void StopWaitingForLayout()
        {
            if (!_waitingForLayout) return;
            _badge.LayoutUpdated -= LayoutReady;
            _waitingForLayout = false;
        }

        private void ReleaseShadows()
        {
            if (_shadows is not { } shadows) return;
            _shadows = null;
            _owner.Safely("分离收藏星芒阴影", () => ElementCompositionPreview.SetElementChildVisual(_shadowHost, null));
            _owner.Safely("清空收藏星芒阴影容器", shadows.Children.RemoveAll);
            foreach (var spark in _sparks)
            {
                ReleaseLayer(spark.Glow);
                ReleaseLayer(spark.Underlay);
            }
            _owner.Safely("释放星芒阴影容器", shadows.Dispose);

            void ReleaseLayer(ShadowLayer layer)
            {
                if (layer.Sprite is { } sprite)
                {
                    layer.Sprite = null;
                    _owner.Safely("解绑星芒投影", () => sprite.Shadow = null);
                    _owner.Safely("释放星芒视觉", sprite.Dispose);
                }
                if (layer.Shadow is { } shadow)
                {
                    layer.Shadow = null;
                    // Both shadows borrow the mask owned by the XAML Path.
                    _owner.Safely("解绑星芒遮罩", () => shadow.Mask = null);
                    _owner.Safely("释放星芒投影", shadow.Dispose);
                }
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _badge.Loaded -= Loaded;
            _badge.Unloaded -= Unloaded;
            StopWaitingForLayout();
            ReleaseShadows();
            _cover.Children.Remove(_badge);
        }

        private sealed class ShadowLayer
        {
            public SpriteVisual? Sprite { get; set; }
            public DropShadow? Shadow { get; set; }
        }

        private sealed class Spark
        {
            public Path Path { get; }
            public ShadowLayer Underlay { get; } = new();
            public ShadowLayer Glow { get; } = new();

            public Spark(double left, double top, double width, double height)
            {
                var gradient = new RadialGradientBrush
                {
                    Center = new Point(0.5, 0.5), GradientOrigin = new Point(0.5, 0.5),
                    RadiusX = 0.5, RadiusY = 0.5, MappingMode = BrushMappingMode.RelativeToBoundingBox
                };
                gradient.GradientStops.Add(new GradientStop { Offset = 0, Color = Color.FromArgb(255, 255, 255, 255) });
                gradient.GradientStops.Add(new GradientStop { Offset = 0.52, Color = Color.FromArgb(255, 255, 243, 176) });
                gradient.GradientStops.Add(new GradientStop { Offset = 1, Color = Color.FromArgb(204, 245, 183, 0) });
                Path = new Path
                {
                    Width = width, Height = height, IsHitTestVisible = false, Stretch = Stretch.Fill,
                    Data = CreateSparkPath(), Fill = gradient, Stroke = null
                };
                Canvas.SetLeft(Path, left);
                Canvas.SetTop(Path, top);
            }

            private static PathGeometry CreateSparkPath()
            {
                var star = new PathFigure { StartPoint = new Point(50, 0), IsClosed = true, IsFilled = true };
                star.Segments.Add(Curve(53, 40, 57, 47, 100, 50));
                star.Segments.Add(Curve(57, 53, 53, 60, 50, 100));
                star.Segments.Add(Curve(47, 60, 43, 53, 0, 50));
                star.Segments.Add(Curve(43, 47, 47, 40, 50, 0));
                var geometry = new PathGeometry();
                geometry.Figures.Add(star);
                return geometry;

                static BezierSegment Curve(double ax, double ay, double bx, double by, double x, double y) => new()
                {
                    Point1 = new Point(ax, ay), Point2 = new Point(bx, by), Point3 = new Point(x, y)
                };
            }
        }
    }
}
