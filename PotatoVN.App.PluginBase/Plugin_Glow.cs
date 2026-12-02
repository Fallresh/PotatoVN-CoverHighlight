using System;
using System.Linq;
using System.Numerics;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using PotatoVN.App.PluginBase.Models;
using Windows.UI;

namespace PotatoVN.App.PluginBase;

public partial class Plugin
{
    private sealed partial class Decoration : IDisposable
    {
        private readonly Plugin _owner;
        private readonly PageState _page;
        private readonly FrameworkElement _card;
        private readonly FrameworkElement _root;
        private readonly Grid _cover;
        private readonly PointerEventHandler _entered;
        private readonly PointerEventHandler _exited;
        private Panel? _layoutParent;
        private Grid? _overlayGrid;
        // Positioned sibling, behind the cover and outside its rounded composition clip.
        private readonly Canvas _anchor = new() { IsHitTestVisible = false };
        private readonly Canvas _host = new() { IsHitTestVisible = false };
        // Outer, Mid, Core. Outsets affect both the alpha mask and sprite offsets symmetrically.
        private static readonly double[] GlowOutsets = [0, 0.5, 1.5];
        private const double GlowMaskStroke = 4;
        private readonly Rectangle?[] _maskShapes = new Rectangle?[3];
        private readonly CompositionBrush?[] _masks = new CompositionBrush?[3];
        private readonly SpriteVisual?[] _sprites = new SpriteVisual?[3];
        private readonly DropShadow?[] _shadows = new DropShadow?[3];
        private ContainerVisual? _visuals;
        private ContainerVisual? _glowGroup;
        private ShapeVisual? _outlineVisual;
        private CompositionRoundedRectangleGeometry? _outlineGeometry;
        private CompositionSpriteShape? _outlineShape;
        private CompositionBrush? _outlineBrush;
        private (string, string?, string, bool)? _outlinePalette;
        private Look? _look;
        private Look? _appliedLook;
        private GeometryState? _appliedGeometry;
        private bool _disposed;
        private bool _anchorInserted;
        private bool _watchingLayout;
        private bool _layoutPending;
        private bool _pointerInside;

        private readonly record struct Look(string Start, string? Middle, string End, bool Gradient,
            double Thickness, double Intensity, double Blur, bool FavoriteStyle, bool HoverEnabled);
        private readonly record struct GeometryState(double Width, double Height, double Radius, double Left, double Top);

        public Decoration(PageState page, FrameworkElement root, FrameworkElement card, Grid cover)
        {
            _page = page;
            _owner = page.Owner;
            _root = root;
            _card = card;
            _cover = cover;
            _entered = PointerEntered;
            _exited = PointerExited;
            _cover.Loaded += CoverLoaded;
            _cover.Unloaded += CoverUnloaded;
            _cover.SizeChanged += CoverSizeChanged;
            // A transparent sibling of ConnectedElement receives mouse hits in the native template.
            _card.AddHandler(UIElement.PointerEnteredEvent, _entered, handledEventsToo: true);
            _card.AddHandler(UIElement.PointerExitedEvent, _exited, handledEventsToo: true);
            _card.AddHandler(UIElement.PointerCanceledEvent, _exited, handledEventsToo: true);
            _root.LostFocus += RootLostFocus;
        }

        public bool Matches(PageState page, FrameworkElement root, Grid cover) =>
            ReferenceEquals(_page, page) && ReferenceEquals(_root, root) && ReferenceEquals(_cover, cover);

        public void Update(HighlightStyleConfig? style, bool gradient, double thickness, double intensity, double blur,
            bool showStar, bool favoriteStyle, bool hoverEnabled)
        {
            UpdateFavoriteBadge(showStar);

            Look? look = style is null ? null : new Look(style.StartColor, style.MiddleColor, style.EndColor,
                gradient, thickness, intensity, blur, favoriteStyle, hoverEnabled);
            if (_look == look) return;
            _owner.StopCardHover(this);
            _look = look;
            if (look is { } active && WantsVisuals(active)) EnsureAnchor();
            else HideVisuals();
            UpdateLayoutWatch();
            // A recycled card can reuse its last valid shape before the next layout pass.
            if (look is { } next && WantsVisuals(next) && _appliedGeometry is { } geometry && _visuals is not null)
                ApplyStaticLook(next, geometry);
            SyncGeometry();
        }

        public void InvalidateBinding()
        {
            // Hide first: neither failure nor incomplete layout may leave the old identity visible.
            CancelPointer();
            _look = null;
            _appliedLook = null;
            _layoutPending = true;
            HideVisuals();
            _owner.Safely("移除旧绑定星标", () => UpdateFavoriteBadge(false));
        }

        private static bool WantsGlow(Look look) => look.Intensity > 0 && look.Blur > 0;
        private static bool WantsHover(Look look) => look.HoverEnabled &&
            (WantsGlow(look) || look.Thickness > 0 || look.FavoriteStyle);
        private static bool WantsVisuals(Look look) => look.Thickness > 0 || WantsGlow(look) || WantsHover(look);

        private void EnsureAnchor()
        {
            if (_anchorInserted) return;
            // The repeater can publish a bound card before its visual ancestry exists.
            var layoutParent = VisualTreeHelper.GetParent(_cover) as Panel;
            var overlayGrid = layoutParent as Grid ??
                (layoutParent is StackPanel stack ? VisualTreeHelper.GetParent(stack) as Grid : null);
            if (layoutParent is null || overlayGrid is null) return;
            FrameworkElement sibling = ReferenceEquals(overlayGrid, layoutParent) ? _cover : layoutParent;
            var index = overlayGrid.Children.IndexOf(sibling);
            if (index < 0) return;
            if (_anchor.Children.Count == 0)
            {
                var maskStroke = new SolidColorBrush(Colors.White);
                for (var i = 0; i < GlowOutsets.Length; i++)
                {
                    var shape = _maskShapes[i] ??= new Rectangle
                    {
                        IsHitTestVisible = false, Fill = null, Stroke = maskStroke, StrokeThickness = GlowMaskStroke
                    };
                    if (!_host.Children.Contains(shape)) _host.Children.Add(shape);
                    // Hide rendering, not the alpha source.
                    ElementCompositionPreview.GetElementVisual(shape).Opacity = 0;
                }
                _anchor.Children.Add(_host);
                _host.Loaded += HostLoaded;
            }
            _layoutParent = layoutParent;
            _overlayGrid = overlayGrid;
            SyncGridSlot(sibling);
            _anchorInserted = true;
            try { overlayGrid.Children.Insert(index, _anchor); }
            catch
            {
                _anchorInserted = overlayGrid.Children.Contains(_anchor);
                throw;
            }
        }

        private void SyncGridSlot(FrameworkElement sibling)
        {
            if (Grid.GetRow(_anchor) != Grid.GetRow(sibling)) Grid.SetRow(_anchor, Grid.GetRow(sibling));
            if (Grid.GetColumn(_anchor) != Grid.GetColumn(sibling)) Grid.SetColumn(_anchor, Grid.GetColumn(sibling));
            if (Grid.GetRowSpan(_anchor) != Grid.GetRowSpan(sibling)) Grid.SetRowSpan(_anchor, Grid.GetRowSpan(sibling));
            if (Grid.GetColumnSpan(_anchor) != Grid.GetColumnSpan(sibling)) Grid.SetColumnSpan(_anchor, Grid.GetColumnSpan(sibling));
        }

        private void PointerEntered(object sender, PointerRoutedEventArgs args)
        {
            if (args.Pointer.PointerDeviceType != PointerDeviceType.Mouse || !_page.IsActive) return;
            _pointerInside = true;
            if (_look is { } look && WantsHover(look) && _appliedGeometry is not null)
                _owner.Safely("启动悬停光效", () => _owner.StartCardHover(this));
        }

        private void PointerExited(object sender, PointerRoutedEventArgs args)
        {
            if (args.Pointer.PointerDeviceType == PointerDeviceType.Mouse) CancelPointer();
        }

        public void CancelPointer()
        {
            _pointerInside = false;
            _owner.StopCardHover(this);
        }

        private void RootLostFocus(object sender, RoutedEventArgs args) => CancelPointer();

        private void CoverLoaded(object sender, RoutedEventArgs args) => _owner.Safely("加载封面光晕布局", () =>
        {
            UpdateLayoutWatch();
            SyncGeometry();
        });

        private void CoverUnloaded(object sender, RoutedEventArgs args)
        {
            CancelPointer();
            StopLayoutWatch(); // Keep static visuals through the cached-page transition.
        }

        private void HostLoaded(object sender, RoutedEventArgs args) => _owner.Safely("加载外光晕", SyncGeometry);
        private void CoverSizeChanged(object sender, SizeChangedEventArgs args) => _owner.Safely("同步封面尺寸", SyncGeometry);
        private void LayoutReady(object? sender, object args) => _owner.Safely("校验封面布局", SyncGeometry);

        private void UpdateLayoutWatch()
        {
            var listen = !_disposed && _cover.IsLoaded && _look is { } look && WantsVisuals(look);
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
            if (_disposed || _look is not { } look || !_cover.IsLoaded || !WantsVisuals(look)) return;
            // Freeze an already committed appearance on departure, not an outstanding new identity.
            if (!_page.IsActive && _visuals is { IsVisible: true } && _appliedLook == look) return;
            if (!_anchorInserted) EnsureAnchor();
            var w = _cover.ActualWidth;
            var h = _cover.ActualHeight;
            var corners = _cover.CornerRadius;
            // 零尺寸或过渡布局不是回收信号。已提交的静态装饰继续显示。
            if (w <= 0 || h <= 0 || corners.TopLeft != corners.TopRight ||
                corners.TopLeft != corners.BottomRight || corners.TopLeft != corners.BottomLeft ||
                !_anchorInserted || !_host.IsLoaded) return;

            var radius = Math.Min(corners.TopLeft, Math.Min(w, h) / 2);
            var directGrid = ReferenceEquals(_layoutParent, _overlayGrid);
            SyncGridSlot(directGrid ? _cover : _layoutParent!);
            // Arrange offsets are stable across transition animations; all effects share this origin.
            var origin = _cover.ActualOffset - _anchor.ActualOffset;
            if (!directGrid) origin += _layoutParent!.ActualOffset;
            var geometry = new GeometryState(w, h, radius, origin.X, origin.Y);
            if (!_layoutPending && _appliedGeometry == geometry && _appliedLook == look &&
                _visuals is { IsVisible: true }) return;

            // 即使尺寸随后回到旧值，也要补齐此前尚未完成的遮罩布局。
            _layoutPending = true;
            if (Canvas.GetLeft(_host) != origin.X) Canvas.SetLeft(_host, origin.X);
            if (Canvas.GetTop(_host) != origin.Y) Canvas.SetTop(_host, origin.Y);
            if (_host.Width != w) _host.Width = w;
            if (_host.Height != h) _host.Height = h;
            const double layoutTolerance = 0.75;
            var masksReady = true;
            if (WantsGlow(look) || WantsHover(look))
            {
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
            }
            if (!masksReady || Math.Abs(_host.ActualOffset.X - origin.X) > layoutTolerance ||
                Math.Abs(_host.ActualOffset.Y - origin.Y) > layoutTolerance) return;
            if (_visuals is null)
            {
                _visuals = ElementCompositionPreview.GetElementVisual(_host).Compositor.CreateContainerVisual();
                _visuals.IsVisible = false;
                _glowGroup = _visuals.Compositor.CreateContainerVisual();
                _visuals.Children.InsertAtBottom(_glowGroup);
                ElementCompositionPreview.SetElementChildVisual(_host, _visuals);
            }
            var previous = _appliedGeometry;
            if (previous is { } old && (old.Width != w || old.Height != h || old.Radius != radius))
                _owner.StopCardHover(this);
            ApplyStaticLook(look, geometry);
            _appliedGeometry = geometry;
            _layoutPending = false;
            if (_page.IsActive && _pointerInside && WantsHover(look)) _owner.StartCardHover(this);
        }

        private void ApplyStaticLook(Look look, GeometryState geometry)
        {
            var size = new Vector2((float)geometry.Width, (float)geometry.Height);
            _visuals!.Size = size;
            _glowGroup!.Size = size;
            _glowGroup.CenterPoint = new Vector3(size / 2, 0);
            ApplyGlow(look, size);
            ApplyOutline(look, size, (float)geometry.Radius);
            _appliedLook = look;
            _visuals.IsVisible = true;
        }

        private void ApplyOutline(Look look, Vector2 size, float radius)
        {
            var t = (float)look.Thickness;
            if (t <= 0)
            {
                if (_outlineVisual is not null) _outlineVisual.IsVisible = false;
                return;
            }
            var compositor = _visuals!.Compositor;
            if (_outlineVisual is null)
            {
                _outlineGeometry = compositor.CreateRoundedRectangleGeometry();
                _outlineShape = compositor.CreateSpriteShape(_outlineGeometry);
                _outlineVisual = compositor.CreateShapeVisual();
                _outlineVisual.Shapes.Add(_outlineShape);
            }
            // Stroke only: the inner edge meets the cover perimeter, with no fill behind the image.
            _outlineVisual.Offset = new Vector3(-t, -t, 0);
            _outlineVisual.Size = size + new Vector2(2 * t);
            _outlineGeometry!.Offset = new Vector2(t / 2);
            _outlineGeometry.Size = size + new Vector2(t);
            _outlineGeometry.CornerRadius = new Vector2(radius + t / 2);
            _outlineShape!.StrokeThickness = t;
            var palette = (look.Start, look.Middle, look.End, look.Gradient);
            if (_outlinePalette != palette)
            {
                var brush = look.Gradient
                    ? MakeGradient(compositor, ParseColor(look.Start), ParseColor(look.End), look.Middle is { } mid ? ParseColor(mid) : null)
                    : (CompositionBrush)compositor.CreateColorBrush(ParseColor(look.Start));
                _outlineShape!.StrokeBrush = brush;
                _outlineBrush?.Dispose();
                _outlineBrush = brush;
                _outlinePalette = palette;
            }
            // Draw outlines above the static glows, but behind both the focus ring and the cover.
            if (!_outlineVisual.IsVisible) _outlineVisual.IsVisible = true;
            if (_outlineVisual.Parent is null) _visuals.Children.InsertAtTop(_outlineVisual);
        }

        private static CompositionLinearGradientBrush MakeGradient(Compositor compositor, Color start, Color end, Color? middle)
        {
            var brush = compositor.CreateLinearGradientBrush();
            brush.StartPoint = Vector2.Zero;
            brush.EndPoint = Vector2.One;
            AddStop(brush, 0, start);
            if (middle is { } mid) AddStop(brush, 0.5f, mid);
            AddStop(brush, 1, end);
            return brush;
        }

        private static void AddStop(CompositionLinearGradientBrush brush, float offset, Color color)
        {
            // The brush owns the stop for its lifetime; do not Close it while it is attached.
            brush.ColorStops.Add(brush.Compositor.CreateColorGradientStop(offset, color));
        }

        private void ApplyGlow(Look look, Vector2 size)
        {
            if (!WantsGlow(look))
            {
                foreach (var sprite in _sprites.OfType<SpriteVisual>()) sprite.IsVisible = false;
                return;
            }
            var start = ParseColor(look.Start);
            var end = look.Gradient ? ParseColor(look.End) : start;
            var mid = !look.Gradient ? start : look.Middle is { } middle ? ParseColor(middle) : BlendMid(start, end);
            var radius = (float)look.Blur;
            var intensity = (float)look.Intensity;
            Configure(0, end, radius, intensity * .24f, size);
            Configure(1, mid, Math.Max(4.5f, radius * .52f), intensity * .65f, size);
            // A narrow mask provides less alpha at the inner edge. Give the ordinary core a small lift.
            Configure(2, start, Math.Max(2.2f, radius * .22f), Math.Min(1f, intensity * (look.FavoriteStyle ? 1.15f : 1.25f)), size);
        }

        private static Color BlendMid(Color start, Color end) => Color.FromArgb(255,
            (byte)((start.R + end.R) / 2), (byte)((start.G + end.G) / 2), (byte)((start.B + end.B) / 2));

        private CompositionBrush GlowMask(int i) => _masks[i] ??= _maskShapes[i]!.GetAlphaMask();

        private void Configure(int i, Color color, float blur, float opacity, Vector2 size)
        {
            var sprite = _sprites[i];
            var shadow = _shadows[i];
            if (sprite is null || shadow is null)
            {
                var compositor = _visuals!.Compositor;
                _sprites[i] = sprite = compositor.CreateSpriteVisual();
                _shadows[i] = shadow = compositor.CreateDropShadow();
                var inset = -(float)GlowOutsets[i];
                sprite.Offset = new Vector3(inset, inset, 0);
                shadow.Offset = Vector3.Zero;
                shadow.Mask = GlowMask(i);
                sprite.Shadow = shadow;
                _glowGroup!.Children.InsertAtTop(sprite);
            }
            var expandedSize = size + new Vector2(2 * (float)GlowOutsets[i]);
            if (sprite.Size != expandedSize) sprite.Size = expandedSize;
            if (shadow.Color != color) shadow.Color = color;
            if (shadow.BlurRadius != blur) shadow.BlurRadius = blur;
            if (shadow.Opacity != opacity) shadow.Opacity = opacity;
            sprite.IsVisible = true;
        }

        private void HideVisuals()
        {
            _owner.StopCardHover(this);
            if (_visuals is { IsVisible: true } visuals) visuals.IsVisible = false;
        }

        public void Hide()
        {
            CancelPointer();
            _look = null;
            _appliedLook = null;
            _appliedGeometry = null;
            _owner.Safely("移除收藏星芒", () => UpdateFavoriteBadge(false));
            StopLayoutWatch();
            HideVisuals();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _owner.Safely("隐藏封面装饰", Hide);
            _owner.Safely("解绑封面事件", () =>
            {
                _cover.SizeChanged -= CoverSizeChanged;
                _cover.Loaded -= CoverLoaded;
                _cover.Unloaded -= CoverUnloaded;
                _card.RemoveHandler(UIElement.PointerEnteredEvent, _entered);
                _card.RemoveHandler(UIElement.PointerExitedEvent, _exited);
                _card.RemoveHandler(UIElement.PointerCanceledEvent, _exited);
                _root.LostFocus -= RootLostFocus;
                _host.Loaded -= HostLoaded;
            });
            if (_visuals is { } visuals)
            {
                _owner.Safely("解挂 Composition 子视觉", () => ElementCompositionPreview.SetElementChildVisual(_host, null));
                _owner.Safely("清空 Composition 容器", visuals.Children.RemoveAll);
            }
            if (_glowGroup is { } group) _owner.Safely("清空静态投影组", group.Children.RemoveAll);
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
            if (_outlineVisual is not null) _owner.Safely("释放外扩底框视觉", _outlineVisual.Dispose);
            if (_outlineShape is not null) _owner.Safely("释放外扩底框形状", _outlineShape.Dispose);
            if (_outlineBrush is not null) _owner.Safely("释放外扩底框画刷", _outlineBrush.Dispose);
            if (_outlineGeometry is not null) _owner.Safely("释放外扩底框几何", _outlineGeometry.Dispose);
            if (_glowGroup is not null) _owner.Safely("释放静态投影组", _glowGroup.Dispose);
            if (_visuals is not null) _owner.Safely("释放 Composition 容器", _visuals.Dispose);
            foreach (var mask in _masks.OfType<CompositionBrush>())
                _owner.Safely("释放圆角遮罩", mask.Dispose);
            _owner.Safely("移除收藏星芒", () => UpdateFavoriteBadge(false));
            if (_overlayGrid is not null) _owner.Safely("移除外光晕宿主", () => _overlayGrid.Children.Remove(_anchor));
        }
    }
}
