using System;
using System.Numerics;
using Microsoft.UI.Composition;
using Windows.UI;

namespace PotatoVN.App.PluginBase;

public partial class Plugin
{
    private sealed partial class Decoration
    {
        private SpriteVisual? _hoverGlow;
        private DropShadow? _hoverShadow;
        private ShapeVisual? _hoverRing;
        private CompositionRoundedRectangleGeometry? _hoverRingGeometry;
        private CompositionSpriteShape? _hoverRingShape;
        private CompositionLinearGradientBrush? _hoverRingBrush;
        private bool _ordinaryPulse;

        public bool StartHover()
        {
            if (!_pointerInside || !_page.IsActive || !_cover.IsLoaded || _visuals is not { IsVisible: true } visuals ||
                _appliedGeometry is not { } geometry || _look is not { } look || _appliedLook != look || !WantsHover(look)) return false;

            if (!look.FavoriteStyle)
            {
                StartOrdinaryPulse(look);
                return true;
            }

            var compositor = visuals.Compositor;
            var size = new Vector2((float)geometry.Width, (float)geometry.Height);
            // Keep the existing favorite-only pulse and gold sweep independent of the ordinary animation.
            _hoverGlow = compositor.CreateSpriteVisual();
            _hoverShadow = compositor.CreateDropShadow();
            _hoverGlow.Size = size + new Vector2(3);
            _hoverGlow.Offset = new Vector3(-1.5f, -1.5f, 0);
            _hoverGlow.Opacity = 0.35f;
            _hoverShadow.Color = ParseColor("#F5B700");
            _hoverShadow.Mask = GlowMask(2);
            _hoverShadow.Opacity = 0.65f;
            _hoverShadow.BlurRadius = 2.2f;
            _hoverGlow.Shadow = _hoverShadow;
            if (_outlineVisual is { } outline) visuals.Children.InsertBelow(_hoverGlow, outline);
            else visuals.Children.InsertAtTop(_hoverGlow);

            using var ease = compositor.CreateCubicBezierEasingFunction(new Vector2(0.42f, 0), new Vector2(0.58f, 1));
            using var opacity = compositor.CreateScalarKeyFrameAnimation();
            opacity.Duration = TimeSpan.FromSeconds(1.4);
            opacity.IterationBehavior = AnimationIterationBehavior.Forever;
            opacity.InsertKeyFrame(0, 0.35f);
            opacity.InsertKeyFrame(0.5f, 1f, ease);
            opacity.InsertKeyFrame(1, 0.35f, ease);
            _hoverGlow.StartAnimation(nameof(SpriteVisual.Opacity), opacity);

            using var pulse = compositor.CreateScalarKeyFrameAnimation();
            pulse.Duration = opacity.Duration;
            pulse.IterationBehavior = AnimationIterationBehavior.Forever;
            pulse.InsertKeyFrame(0, 2.2f);
            pulse.InsertKeyFrame(0.5f, 3.8f, ease);
            pulse.InsertKeyFrame(1, 2.2f, ease);
            _hoverShadow.StartAnimation(nameof(DropShadow.BlurRadius), pulse);
            StartGoldRing(visuals, size, (float)geometry.Radius);
            return true;
        }

        private void StartOrdinaryPulse(Look look)
        {
            _ordinaryPulse = true;
            var compositor = _visuals!.Compositor;
            using var ease = compositor.CreateCubicBezierEasingFunction(new Vector2(0.42f, 0), new Vector2(0.58f, 1));
            var duration = TimeSpan.FromSeconds(1.3);
            if (WantsGlow(look) && _glowGroup is { } group)
            {
                AnimateOpacity(group, 0.20f);
                using var scale = compositor.CreateVector3KeyFrameAnimation();
                scale.Duration = duration;
                scale.IterationBehavior = AnimationIterationBehavior.Forever;
                var peak = new Vector3(1.022f, 1.022f, 1);
                scale.InsertKeyFrame(0, peak);
                scale.InsertKeyFrame(0.5f, Vector3.One, ease);
                scale.InsertKeyFrame(1, peak, ease);
                group.StartAnimation(nameof(Visual.Scale), scale);
            }
            if (_outlineVisual is { IsVisible: true } outline) AnimateOpacity(outline, 0.55f);

            void AnimateOpacity(Visual visual, float low)
            {
                using var opacity = compositor.CreateScalarKeyFrameAnimation();
                opacity.Duration = duration;
                opacity.IterationBehavior = AnimationIterationBehavior.Forever;
                opacity.InsertKeyFrame(0, 1f);
                opacity.InsertKeyFrame(0.5f, low, ease);
                opacity.InsertKeyFrame(1, 1f, ease);
                visual.StartAnimation(nameof(Visual.Opacity), opacity);
            }
        }

        private void StartGoldRing(ContainerVisual visuals, Vector2 size, float radius)
        {
            var compositor = visuals.Compositor;
            const float outset = 2f;
            const float stroke = 2f;
            var expanded = size + new Vector2(2 * outset);
            _hoverRing = compositor.CreateShapeVisual();
            _hoverRing.Size = expanded;
            _hoverRing.Offset = new Vector3(-outset, -outset, 0);
            _hoverRingGeometry = compositor.CreateRoundedRectangleGeometry();
            // Inset the path by half the stroke; its outside edge is precisely +2 DIP.
            _hoverRingGeometry.Offset = new Vector2(stroke / 2);
            _hoverRingGeometry.Size = expanded - new Vector2(stroke);
            _hoverRingGeometry.CornerRadius = new Vector2(radius + outset - stroke / 2);
            _hoverRingShape = compositor.CreateSpriteShape(_hoverRingGeometry);
            _hoverRingShape.StrokeThickness = stroke;
            _hoverRingBrush = compositor.CreateLinearGradientBrush();
            _hoverRingBrush.MappingMode = CompositionMappingMode.Absolute;
            _hoverRingBrush.StartPoint = new Vector2(0, expanded.Y / 2);
            _hoverRingBrush.EndPoint = new Vector2(expanded.X, expanded.Y / 2);
            _hoverRingBrush.CenterPoint = expanded / 2;
            AddStop(_hoverRingBrush, 0, ParseColor("#FFF7CC"));
            AddStop(_hoverRingBrush, 0.32f, ParseColor("#F5B700"));
            AddStop(_hoverRingBrush, 0.68f, ParseColor("#D97706"));
            AddStop(_hoverRingBrush, 1, ParseColor("#FFF7CC"));
            _hoverRingShape.StrokeBrush = _hoverRingBrush;
            _hoverRing.Shapes.Add(_hoverRingShape);
            visuals.Children.InsertAtTop(_hoverRing);
            using var linear = compositor.CreateLinearEasingFunction();
            using var rotation = compositor.CreateScalarKeyFrameAnimation();
            rotation.Duration = TimeSpan.FromSeconds(2.8);
            rotation.IterationBehavior = AnimationIterationBehavior.Forever;
            rotation.InsertKeyFrame(0, 0);
            rotation.InsertKeyFrame(1, 360, linear);
            _hoverRingBrush.StartAnimation(nameof(CompositionLinearGradientBrush.RotationAngleInDegrees), rotation);
        }

        public void StopHover()
        {
            // Animation cancellation never hides the committed glow, outline or star.
            if (_ordinaryPulse)
            {
                _ordinaryPulse = false;
                if (_glowGroup is { } group)
                {
                    _owner.Safely("恢复静态光晕透明度", () => RestoreOpacity(group));
                    _owner.Safely("恢复静态光晕缩放", () =>
                    {
                        group.StopAnimation(nameof(Visual.Scale));
                        group.Scale = Vector3.One;
                    });
                }
                if (_outlineVisual is { } outline)
                    _owner.Safely("恢复静态外框透明度", () => RestoreOpacity(outline));
            }
            var glow = _hoverGlow;
            var shadow = _hoverShadow;
            var ring = _hoverRing;
            var shape = _hoverRingShape;
            var geometry = _hoverRingGeometry;
            var brush = _hoverRingBrush;
            _hoverGlow = null;
            _hoverShadow = null;
            _hoverRing = null;
            _hoverRingShape = null;
            _hoverRingGeometry = null;
            _hoverRingBrush = null;
            if (glow is not null)
            {
                _owner.Safely("停止悬停透明度动画", () => glow.StopAnimation(nameof(SpriteVisual.Opacity)));
                _owner.Safely("隐藏悬停光晕", () => glow.IsVisible = false);
                _owner.Safely("移除悬停光晕", () => (glow.Parent as ContainerVisual)?.Children.Remove(glow));
                _owner.Safely("解绑悬停投影", () => glow.Shadow = null);
                _owner.Safely("释放悬停光晕", glow.Dispose);
            }
            if (shadow is not null)
            {
                _owner.Safely("停止悬停扩散动画", () => shadow.StopAnimation(nameof(DropShadow.BlurRadius)));
                _owner.Safely("解绑悬停圆角遮罩", () => shadow.Mask = null);
                _owner.Safely("释放悬停投影", shadow.Dispose);
            }
            if (brush is not null)
                _owner.Safely("停止收藏流光动画", () => brush.StopAnimation(nameof(CompositionLinearGradientBrush.RotationAngleInDegrees)));
            if (ring is not null)
            {
                _owner.Safely("隐藏收藏流光", () => ring.IsVisible = false);
                _owner.Safely("移除收藏流光", () => (ring.Parent as ContainerVisual)?.Children.Remove(ring));
                _owner.Safely("释放收藏流光视觉", ring.Dispose);
            }
            if (shape is not null) _owner.Safely("释放收藏流光形状", shape.Dispose);
            if (geometry is not null) _owner.Safely("释放收藏流光几何", geometry.Dispose);
            if (brush is not null) _owner.Safely("释放收藏流光画刷", brush.Dispose);
        }

        private static void RestoreOpacity(Visual visual)
        {
            visual.StopAnimation(nameof(Visual.Opacity));
            visual.Opacity = 1f;
        }
    }
}
