using System;
using System.Linq;
using System.Numerics;
using Microsoft.UI;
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
    private sealed class Decoration : IDisposable
    {
        private readonly Plugin _owner;
        private readonly Grid _cover;
        private readonly Canvas _outline = new() { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        private readonly Path _outlinePath = new() { IsHitTestVisible = false, Opacity = 0.80, Stretch = Stretch.None };
        private readonly PathGeometry _outlineGeometry = new() { FillRule = FillRule.EvenOdd };
        private readonly Border _favoriteStar = new()
        {
            IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(6, 6, 0, 0),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(4, 1, 4, 1),
            Background = new SolidColorBrush(Color.FromArgb(210, 38, 26, 14)),
            Child = new TextBlock { Text = "★", FontSize = 13, Foreground = new SolidColorBrush(Colors.Gold) },
            Visibility = Visibility.Collapsed
        };
        private readonly Panel? _layoutParent;
        private readonly Grid? _overlayGrid;
        // Canvas 不以子元素的大小参与测量；保留原 XAML 拓扑，不移动封面或标题。
        private readonly Canvas _anchor = new() { IsHitTestVisible = false };
        private readonly Canvas _host = new() { IsHitTestVisible = false };
        // 顺序为 Outer、Mid、Core。尺寸扩大 2e，Sprite 向左上移 e；投影本身始终零偏移。
        private static readonly double[] GlowOutsets = [0, 0.5, 1.5];
        private readonly Rectangle?[] _maskShapes = new Rectangle?[3];
        private readonly CompositionBrush?[] _masks = new CompositionBrush?[3];
        private readonly SpriteVisual?[] _sprites = new SpriteVisual?[3];
        private readonly DropShadow?[] _shadows = new DropShadow?[3];
        private ContainerVisual? _visuals;
        private Look? _look;
        private GeometryState? _appliedGeometry;
        private bool _disposed;
        private bool _anchorInserted;
        private bool _watchingLayout;

        private readonly record struct Look(string Start, string? Middle, string End, bool Gradient,
            double Thickness, double Intensity, double Blur, bool ShowStar);
        private readonly record struct GeometryState(double Width, double Height, double Radius, double Left, double Top);

        public Decoration(Plugin owner, Grid cover)
        {
            _owner = owner;
            _cover = cover;
            _layoutParent = VisualTreeHelper.GetParent(cover) as Panel;
            _overlayGrid = _layoutParent as Grid ?? (_layoutParent is StackPanel stack ? VisualTreeHelper.GetParent(stack) as Grid : null);
            _cover.Loaded += CoverLoaded;
            _cover.Unloaded += CoverUnloaded;
            _cover.SizeChanged += CoverSizeChanged;
        }

        public bool Matches(Grid cover) => ReferenceEquals(_cover, cover);

        public void Update(HighlightStyleConfig style, bool gradient, double thickness, double intensity, double blur,
            bool showStar)
        {
            var look = new Look(style.StartColor, style.MiddleColor, style.EndColor, gradient,
                thickness, intensity, blur, showStar);
            if (_look == look) return;
            var previous = _look;
            _look = look;
            _appliedGeometry = null;
            if (showStar && !_cover.Children.Contains(_favoriteStar)) _cover.Children.Add(_favoriteStar);
            _favoriteStar.Visibility = showStar ? Visibility.Visible : Visibility.Collapsed;

            if (thickness > 0)
            {
                if (!_cover.Children.Contains(_outline))
                {
                    _outlinePath.Data = _outlineGeometry;
                    _outline.Children.Add(_outlinePath);
                    // 原生封面图在索引 0，状态和来源角标位于描边之上。
                    _cover.Children.Insert(1, _outline);
                }
                if (previous is null || previous.Value.Thickness == 0 || previous.Value.Start != look.Start ||
                    previous.Value.Middle != look.Middle || previous.Value.End != look.End || previous.Value.Gradient != gradient)
                    _outlinePath.Fill = CreateHighlightBrush(style, gradient);
            }
            else _outline.Visibility = Visibility.Collapsed;

            if (WantsGlow(look)) EnsureAnchor();
            else HideGlow();

            UpdateLayoutWatch();
            SyncGeometry();
        }

        private static bool WantsGlow(Look look) => look.Intensity > 0 && look.Blur > 0;

        private void EnsureAnchor()
        {
            if (_anchorInserted || _overlayGrid is null || _layoutParent is null) return;
            FrameworkElement sibling = ReferenceEquals(_overlayGrid, _layoutParent) ? _cover : _layoutParent;
            var index = _overlayGrid.Children.IndexOf(sibling);
            if (index < 0) return;
            _anchor.Children.Add(_host);
            var maskFill = new SolidColorBrush(Colors.White);
            for (var i = 0; i < GlowOutsets.Length; i++)
            {
                var shape = _maskShapes[i] = new Rectangle { IsHitTestVisible = false, Fill = maskFill };
                _host.Children.Add(shape);
                // 只隐藏用于生成遮罩的形状，不将 XAML Shape.Opacity 或 Fill 置为透明。
                ElementCompositionPreview.GetElementVisual(shape).Opacity = 0;
            }
            _host.Loaded += HostLoaded;
            SyncGridSlot(sibling);
            _overlayGrid.Children.Insert(index, _anchor);
            _anchorInserted = true;
        }

        private void SyncGridSlot(FrameworkElement sibling)
        {
            if (Grid.GetRow(_anchor) != Grid.GetRow(sibling)) Grid.SetRow(_anchor, Grid.GetRow(sibling));
            if (Grid.GetColumn(_anchor) != Grid.GetColumn(sibling)) Grid.SetColumn(_anchor, Grid.GetColumn(sibling));
            if (Grid.GetRowSpan(_anchor) != Grid.GetRowSpan(sibling)) Grid.SetRowSpan(_anchor, Grid.GetRowSpan(sibling));
            if (Grid.GetColumnSpan(_anchor) != Grid.GetColumnSpan(sibling)) Grid.SetColumnSpan(_anchor, Grid.GetColumnSpan(sibling));
        }

        private void CoverLoaded(object sender, RoutedEventArgs args) => _owner.Safely("加载封面光晕布局", () =>
        {
            UpdateLayoutWatch();
            SyncGeometry();
        });
        // 缓存页离开时只暂停监听，不隐藏已经对齐的光晕。
        private void CoverUnloaded(object sender, RoutedEventArgs args) => StopLayoutWatch();
        private void HostLoaded(object sender, RoutedEventArgs args) => _owner.Safely("加载外光晕", SyncGeometry);
        private void CoverSizeChanged(object sender, SizeChangedEventArgs args) => _owner.Safely("同步封面尺寸", SyncGeometry);
        private void LayoutReady(object? sender, object args) => _owner.Safely("校验封面布局", SyncGeometry);

        private void UpdateLayoutWatch()
        {
            var listen = !_disposed && _cover.IsLoaded && _look is { } look && (look.Thickness > 0 || WantsGlow(look));
            if (!listen) { StopLayoutWatch(); return; }
            if (_watchingLayout) return;
            _cover.LayoutUpdated += LayoutReady;
            _watchingLayout = true;
        }

        private void StopLayoutWatch()
        {
            if (!_watchingLayout) return;
            _cover.LayoutUpdated -= LayoutReady;
            _watchingLayout = false;
        }

        private void SyncGeometry()
        {
            if (_disposed || _look is not { } look || !_cover.IsLoaded) return;
            var w = _cover.ActualWidth;
            var h = _cover.ActualHeight;
            var corners = _cover.CornerRadius;
            if (w <= 0 || h <= 0 || corners.TopLeft != corners.TopRight ||
                corners.TopLeft != corners.BottomRight || corners.TopLeft != corners.BottomLeft)
            {
                _outline.Visibility = Visibility.Collapsed;
                HideGlow();
                _appliedGeometry = null;
                return;
            }

            var radius = Math.Min(corners.TopLeft, Math.Min(w, h) / 2);
            var origin = Vector3.Zero;
            var canGlow = WantsGlow(look) && _anchorInserted && _host.IsLoaded;
            if (canGlow)
            {
                var directGrid = ReferenceEquals(_layoutParent, _overlayGrid);
                SyncGridSlot(directGrid ? _cover : _layoutParent!);
                // ActualOffset 是 arrange 相对父级的纯布局值。它已含 Margin/Alignment，
                // 不读取 Translation、RenderTransform 或跨祖先坐标变换，也不缓存导航动画的瞬时位置。
                origin = _cover.ActualOffset - _anchor.ActualOffset;
                if (!directGrid) origin += _layoutParent!.ActualOffset;
            }

            var geometry = new GeometryState(w, h, radius, origin.X, origin.Y);
            if (_appliedGeometry == geometry && (!canGlow || _visuals is { IsVisible: true })) return;
            if (_appliedGeometry is not { } prior || prior.Width != w || prior.Height != h || prior.Radius != radius)
                SyncOutline(look.Thickness, w, h, radius);
            if (!canGlow) { _appliedGeometry = geometry; return; }

            if (Canvas.GetLeft(_host) != origin.X) Canvas.SetLeft(_host, origin.X);
            if (Canvas.GetTop(_host) != origin.Y) Canvas.SetTop(_host, origin.Y);
            if (_host.Width != w) _host.Width = w;
            if (_host.Height != h) _host.Height = h;
            // 等三层遮罩和 Canvas 确认自己的布局，再显示/更新；缓存页保持原视觉。
            const double layoutTolerance = 0.75; // DPI 布局取整可能产生亚 DIP 差；绝不接受未测量的零尺寸。
            var masksReady = true;
            for (var i = 0; i < GlowOutsets.Length; i++)
            {
                var shape = _maskShapes[i]!;
                var outset = GlowOutsets[i];
                var width = w + 2 * outset;
                var height = h + 2 * outset;
                var corner = radius + outset;
                if (shape.Width != width) shape.Width = width;
                if (shape.Height != height) shape.Height = height;
                if (shape.RadiusX != corner) shape.RadiusX = corner;
                if (shape.RadiusY != corner) shape.RadiusY = corner;
                masksReady &= shape.ActualWidth > 0 && shape.ActualHeight > 0 &&
                    Math.Abs(shape.ActualWidth - width) <= layoutTolerance && Math.Abs(shape.ActualHeight - height) <= layoutTolerance;
            }
            if (!masksReady || Math.Abs(_host.ActualOffset.X - origin.X) > layoutTolerance ||
                Math.Abs(_host.ActualOffset.Y - origin.Y) > layoutTolerance)
            {
                HideGlow();
                _appliedGeometry = null;
                return;
            }
            ApplyGlow(look, w, h);
            _appliedGeometry = geometry;
        }

        private void SyncOutline(double thickness, double w, double h, double radius)
        {
            if (thickness <= 0) return;
            // 填充两个同心圆角矩形的差集，不靠居中描边。外轮廓沿封面圆角，内轮廓均匀内缩。
            var t = Math.Min(thickness, Math.Min(w, h) / 2);
            _outlineGeometry.Figures.Clear();
            _outlineGeometry.Figures.Add(RoundedOutline(0, 0, w, h, radius));
            if (w > 2 * t && h > 2 * t)
                _outlineGeometry.Figures.Add(RoundedOutline(t, t, w - t, h - t, Math.Max(0, radius - t)));
            _outline.Visibility = Visibility.Visible;
        }

        private static PathFigure RoundedOutline(double l, double t, double r, double b, double radius)
        {
            var figure = new PathFigure { StartPoint = new Point(l + radius, t), IsClosed = true, IsFilled = true };
            Line(r - radius, t);
            Arc(r, t + radius);
            Line(r, b - radius);
            Arc(r - radius, b);
            Line(l + radius, b);
            Arc(l, b - radius);
            Line(l, t + radius);
            Arc(l + radius, t);
            return figure;

            void Line(double x, double y) => figure.Segments.Add(new LineSegment { Point = new Point(x, y) });
            void Arc(double x, double y)
            {
                if (radius <= 0) return;
                figure.Segments.Add(new ArcSegment
                {
                    Point = new Point(x, y), Size = new Windows.Foundation.Size(radius, radius),
                    SweepDirection = SweepDirection.Clockwise
                });
            }
        }

        private void ApplyGlow(Look look, double w, double h)
        {
            if (_visuals is null)
            {
                _visuals = ElementCompositionPreview.GetElementVisual(_host).Compositor.CreateContainerVisual();
                _visuals.Offset = Vector3.Zero;
                _visuals.IsVisible = false;
                ElementCompositionPreview.SetElementChildVisual(_host, _visuals);
            }
            var size = new Vector2((float)w, (float)h);
            if (_visuals.Size != size) _visuals.Size = size;
            var start = ParseColor(look.Start);
            var end = look.Gradient ? ParseColor(look.End) : start;
            var mid = !look.Gradient ? start : look.Middle is { } middle ? ParseColor(middle) : BlendMid(start, end);
            var radius = (float)look.Blur;
            var intensity = (float)look.Intensity;
            // 外浅内浓，从外围到亮芯依次叠放；封面仍绘制在三层光晕之上。
            Configure(0, end, radius, intensity * .24f, size);
            Configure(1, mid, Math.Max(4.5f, radius * .52f), intensity * .65f, size);
            Configure(2, start, Math.Max(2.2f, radius * .22f), Math.Min(1f, intensity * 1.15f), size);
            _visuals.IsVisible = true;
        }

        private static Color BlendMid(Color start, Color end) => Color.FromArgb(255,
            (byte)((start.R + end.R) / 2), (byte)((start.G + end.G) / 2), (byte)((start.B + end.B) / 2));

        private void Configure(int i, Color color, float blur, float opacity, Vector2 size)
        {
            var sprite = _sprites[i];
            var shadow = _shadows[i];
            if (sprite is null || shadow is null)
            {
                var compositor = _visuals!.Compositor;
                var mask = _masks[i] ??= _maskShapes[i]!.GetAlphaMask();
                _sprites[i] = sprite = compositor.CreateSpriteVisual();
                _shadows[i] = shadow = compositor.CreateDropShadow();
                var inset = -(float)GlowOutsets[i];
                sprite.Offset = new Vector3(inset, inset, 0);
                shadow.Offset = Vector3.Zero;
                shadow.Mask = mask;
                sprite.Shadow = shadow;
                _visuals.Children.InsertAtTop(sprite);
            }
            var expandedSize = size + new Vector2(2 * (float)GlowOutsets[i]);
            if (sprite.Size != expandedSize) sprite.Size = expandedSize;
            if (shadow.Color != color) shadow.Color = color;
            if (shadow.BlurRadius != blur) shadow.BlurRadius = blur;
            if (shadow.Opacity != opacity) shadow.Opacity = opacity;
        }

        private void HideGlow()
        {
            if (_visuals is { IsVisible: true } visuals) visuals.IsVisible = false;
        }

        public void Hide()
        {
            _look = null;
            _appliedGeometry = null;
            _outline.Visibility = Visibility.Collapsed;
            _favoriteStar.Visibility = Visibility.Collapsed;
            StopLayoutWatch();
            HideGlow();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _owner.Safely("隐藏封面装饰", Hide);
            _owner.Safely("解绑封面尺寸", () => _cover.SizeChanged -= CoverSizeChanged);
            _owner.Safely("解绑封面加载", () => _cover.Loaded -= CoverLoaded);
            _owner.Safely("解绑封面离树", () => _cover.Unloaded -= CoverUnloaded);
            _owner.Safely("解绑外光晕加载", () => _host.Loaded -= HostLoaded);
            if (_visuals is { } visuals)
            {
                _owner.Safely("解挂 Composition 子视觉", () => ElementCompositionPreview.SetElementChildVisual(_host, null));
                _owner.Safely("清空 Composition 容器", visuals.Children.RemoveAll);
            }
            foreach (var sprite in _sprites.OfType<SpriteVisual>())
            {
                _owner.Safely("解挂投影", () => sprite.Shadow = null);
                _owner.Safely("释放投影视觉", sprite.Dispose);
            }
            foreach (var shadow in _shadows.OfType<DropShadow>())
            {
                _owner.Safely("解绑圆角遮罩", () => shadow.Mask = null);
                _owner.Safely("释放投影对象", shadow.Dispose);
            }
            if (_visuals is not null) _owner.Safely("释放 Composition 容器", _visuals.Dispose);
            foreach (var mask in _masks.OfType<CompositionBrush>())
                _owner.Safely("释放圆角遮罩", mask.Dispose);
            _owner.Safely("移除描边", () => _cover.Children.Remove(_outline));
            _owner.Safely("移除收藏星标", () => _cover.Children.Remove(_favoriteStar));
            if (_overlayGrid is not null) _owner.Safely("移除外光晕宿主", () => _overlayGrid.Children.Remove(_anchor));
        }
    }
}
