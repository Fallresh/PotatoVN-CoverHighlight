using System;
using System.Collections.Generic;
using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using PotatoVN.App.PluginBase.Models;
using Windows.Foundation;
using Windows.UI;

namespace PotatoVN.App.PluginBase;

public partial class Plugin
{
    private sealed partial class Decoration
    {
        private FavoriteBadge? _favoriteBadge;

        public void UpdateFavoriteBadge(bool show)
        {
            var style = _owner._data.FavoriteStarStyle;
            if (show && _favoriteBadge?.Style == style) return;
            if (_favoriteBadge is { } old)
            {
                _favoriteBadge = null;
                _owner.Safely("释放旧收藏星标", old.Dispose);
            }
            if (!show) return;

            _owner.Safely("挂载收藏星标", () =>
            {
                var badge = new FavoriteBadge(_owner, _cover, style);
                try
                {
                    badge.Attach();
                    _favoriteBadge = badge;
                }
                catch
                {
                    _owner.Safely("清理未挂载的收藏星标", badge.Dispose);
                    throw;
                }
            });
        }
    }

    private sealed class FavoriteBadge : IDisposable
    {
        private readonly Plugin _owner;
        private readonly Grid _cover;
        private readonly Canvas _badge;
        private readonly Canvas? _shadowHost;
        private readonly List<ShadowLayer> _layers = new(2);
        private ContainerVisual? _shadows;
        private bool _waitingForLayout;
        private bool _disposed;

        public FavoriteStarStyle Style { get; }

        public FavoriteBadge(Plugin owner, Grid cover, FavoriteStarStyle style)
        {
            _owner = owner;
            _cover = cover;
            Style = style;
            var (width, height, inset) = style switch
            {
                FavoriteStarStyle.CornerFold => (FoldSize, FoldSize, 0d),
                FavoriteStarStyle.SoftHaloStar => (26.25d, 24d, 6.5d),
                _ => (21d, 21d, 7d)
            };
            _badge = new Canvas
            {
                Width = width, Height = height, Margin = new Thickness(inset, 0, 0, inset),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom,
                IsHitTestVisible = false
            };
            // The fold belongs inside the cover grid so the cover's existing corner radius clips it.
            if (style is FavoriteStarStyle.CornerFold or FavoriteStarStyle.SoftHaloStar)
                _shadowHost = new Canvas { Width = width, Height = height, IsHitTestVisible = false };

            switch (style)
            {
                case FavoriteStarStyle.CornerFold: BuildCornerFold(); break;
                case FavoriteStarStyle.SoftHaloStar: BuildSoftHalo(); break;
                default: BuildGlassCircle(); break;
            }
        }

        private void BuildGlassCircle()
        {
            Place(new Border
            {
                Width = 21, Height = 21, CornerRadius = new CornerRadius(10.5), IsHitTestVisible = false,
                Background = new SolidColorBrush(Argb(0xA8181A20)),
                BorderThickness = new Thickness(1),
                BorderBrush = Linear(new Point(0, 0), new Point(1, 1), (0, 0xE6FFF3B0), (1, 0x99D97706))
            });
            Place(Spark(11.5, 11.5, 4, Radial((0, 0xFFFFFFFF), (0.48, 0xFFFEF08A), (1, 0xFFF5B700))), 4.75, 4.75);
        }

        private const double FoldSize = 31;

        private void BuildCornerFold()
        {
            var triangle = new PathFigure { StartPoint = new Point(0, 0), IsClosed = true, IsFilled = true };
            triangle.Segments.Add(new LineSegment { Point = new Point(FoldSize, FoldSize) });
            triangle.Segments.Add(new LineSegment { Point = new Point(0, FoldSize) });
            var geometry = new PathGeometry();
            geometry.Figures.Add(triangle);
            Place(new Path
            {
                Width = FoldSize, Height = FoldSize, Data = geometry, Stretch = Stretch.None, IsHitTestVisible = false,
                Fill = Linear(new Point(0, 1), new Point(0.5, 0.5), (0, 0xF2FDE047), (0.55, 0xF5F59E0B), (1, 0xF5D97706))
            });
            Place(new Line
            {
                X1 = 0, Y1 = 0, X2 = FoldSize, Y2 = FoldSize, StrokeThickness = 1,
                Stroke = new SolidColorBrush(Argb(0xCCFFFFFF)), IsHitTestVisible = false
            });
            Place(_shadowHost!);
            AddSpark(5.25, 15, 11.5, 11.5, 4, new SolidColorBrush(Argb(0xFFFFFFFF)), 0xFF361900, 0.22f, 3f);
        }

        private void BuildSoftHalo()
        {
            Place(new Ellipse
            {
                Width = 29, Height = 29, IsHitTestVisible = false,
                Fill = Radial((0, 0xB02A1800), (0.5, 0x382A1800), (1, 0x002A1800))
            }, -5.75, 0);
            Place(_shadowHost!);
            var gold = Radial((0, 0xFFFFFFFF), (0.55, 0xFFFDE047), (1, 0xFFE58A00));
            AddSpark(0, 5, 17.5, 19, 7, gold, 0xFFF59E0B, 0.44f, 5.5f);
            AddSpark(18.25, 0, 8, 8, 6, gold, 0xFFF59E0B, 0.38f, 4f);
        }

        private void Place(FrameworkElement element, double left = 0, double top = 0)
        {
            Canvas.SetLeft(element, left);
            Canvas.SetTop(element, top);
            _badge.Children.Add(element);
        }

        private void AddSpark(double left, double top, double width, double height, double waist,
            Brush fill, uint shadowColor, float shadowOpacity, float shadowBlur)
        {
            var path = Spark(width, height, waist, fill);
            Place(path, left, top);
            _layers.Add(new ShadowLayer(path, Argb(shadowColor), shadowOpacity, shadowBlur));
        }

        private static Path Spark(double width, double height, double waist, Brush fill)
        {
            var star = new PathFigure { StartPoint = new Point(50, 0), IsClosed = true, IsFilled = true };
            star.Segments.Add(Curve(50 + waist, 40, 57, 50 - waist, 100, 50));
            star.Segments.Add(Curve(57, 50 + waist, 50 + waist, 60, 50, 100));
            star.Segments.Add(Curve(50 - waist, 60, 43, 50 + waist, 0, 50));
            star.Segments.Add(Curve(43, 50 - waist, 50 - waist, 40, 50, 0));
            var geometry = new PathGeometry();
            geometry.Figures.Add(star);
            return new Path
            {
                Width = width, Height = height, IsHitTestVisible = false, Stretch = Stretch.Fill,
                Data = geometry, Fill = fill, Stroke = null
            };

            static BezierSegment Curve(double ax, double ay, double bx, double by, double x, double y) => new()
            {
                Point1 = new Point(ax, ay), Point2 = new Point(bx, by), Point3 = new Point(x, y)
            };
        }

        private static Color Argb(uint value) => Color.FromArgb((byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value);

        private static RadialGradientBrush Radial(params (double Offset, uint Color)[] stops)
        {
            var brush = new RadialGradientBrush
            {
                Center = new Point(0.5, 0.5), GradientOrigin = new Point(0.5, 0.5),
                RadiusX = 0.5, RadiusY = 0.5, MappingMode = BrushMappingMode.RelativeToBoundingBox
            };
            foreach (var (offset, color) in stops) brush.GradientStops.Add(new GradientStop { Offset = offset, Color = Argb(color) });
            return brush;
        }

        private static LinearGradientBrush Linear(Point start, Point end, params (double Offset, uint Color)[] stops)
        {
            var brush = new LinearGradientBrush { StartPoint = start, EndPoint = end };
            foreach (var (offset, color) in stops) brush.GradientStops.Add(new GradientStop { Offset = offset, Color = Argb(color) });
            return brush;
        }

        public void Attach()
        {
            if (_shadowHost is not null)
            {
                _badge.Loaded += Loaded;
                _badge.Unloaded += Unloaded;
            }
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
            if (_disposed || !_badge.IsLoaded || _shadowHost is not { } host) return;
            foreach (var layer in _layers)
                if (layer.Path.ActualWidth <= 0 || layer.Path.ActualHeight <= 0) return;
            StopWaitingForLayout();
            // The XAML badge stays visible if a native shadow cannot be created.
            _owner.Safely("创建收藏星标阴影", () =>
            {
                try
                {
                    var compositor = ElementCompositionPreview.GetElementVisual(host).Compositor;
                    var shadows = _shadows = compositor.CreateContainerVisual();
                    foreach (var layer in _layers)
                    {
                        var mask = layer.Path.GetAlphaMask() ?? throw new InvalidOperationException("收藏星标未生成 AlphaMask。");
                        var shadow = layer.Shadow = compositor.CreateDropShadow();
                        shadow.Mask = mask;
                        shadow.Color = layer.Color;
                        shadow.Opacity = layer.Opacity;
                        shadow.BlurRadius = layer.Blur;
                        shadow.Offset = Vector3.Zero;
                        var sprite = layer.Sprite = compositor.CreateSpriteVisual();
                        sprite.Size = new Vector2((float)layer.Path.ActualWidth, (float)layer.Path.ActualHeight);
                        sprite.Offset = new Vector3((float)Canvas.GetLeft(layer.Path), (float)Canvas.GetTop(layer.Path), 0);
                        sprite.Shadow = shadow;
                        shadows.Children.InsertAtTop(sprite);
                    }
                    ElementCompositionPreview.SetElementChildVisual(host, shadows);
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
            _owner.Safely("分离收藏星标阴影", () => ElementCompositionPreview.SetElementChildVisual(_shadowHost!, null));
            _owner.Safely("清空收藏星标阴影容器", shadows.Children.RemoveAll);
            foreach (var layer in _layers)
            {
                if (layer.Sprite is { } sprite)
                {
                    layer.Sprite = null;
                    _owner.Safely("解绑星标投影", () => sprite.Shadow = null);
                    _owner.Safely("释放星标视觉", sprite.Dispose);
                }
                if (layer.Shadow is { } shadow)
                {
                    layer.Shadow = null;
                    // The mask belongs to the XAML Path; only drop our shadow's reference.
                    _owner.Safely("解绑星标遮罩", () => shadow.Mask = null);
                    _owner.Safely("释放星标投影", shadow.Dispose);
                }
            }
            _owner.Safely("释放星标阴影容器", shadows.Dispose);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _badge.Loaded -= Loaded;
            _badge.Unloaded -= Unloaded;
            StopWaitingForLayout();
            ReleaseShadows();
            _owner.Safely("移除星标控件", () => _cover.Children.Remove(_badge));
            _owner.Safely("清空星标控件", _badge.Children.Clear);
            _layers.Clear();
        }

        private sealed class ShadowLayer(Path path, Color color, float opacity, float blur)
        {
            public Path Path { get; } = path;
            public Color Color { get; } = color;
            public float Opacity { get; } = opacity;
            public float Blur { get; } = blur;
            public SpriteVisual? Sprite { get; set; }
            public DropShadow? Shadow { get; set; }
        }
    }
}
