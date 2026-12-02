using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using PotatoVN.App.PluginBase.Models;
using Windows.Foundation;
using Windows.UI;

namespace PotatoVN.App.PluginBase;

public partial class Plugin
{
    public FrameworkElement CreateSettingUi()
    {
        var panel = new StackPanel
        {
            Padding = new Thickness(12, 4, 12, 12),
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        panel.Children.Add(new TextBlock { Text = DisplayName, FontSize = 20, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new TextBlock
        {
            Text = "状态高光与特别收藏按卡片即时刷新；颜色输入需为 #RRGGBB。",
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap
        });

        var savedNotice = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        if (_recoveredFromInvalidJson)
            SetNotice("原设置无法读取，当前显示默认值。编辑并保存前不会覆盖原数据。");
        panel.Children.Add(savedNotice);

        var refreshPreviews = new List<Action>();
        var resetColorEditors = new List<Action>();
        var resetting = false;

        var defaults = new PluginData();
        var core = new StackPanel { Spacing = 3 };
        var coreHeader = new Grid { ColumnSpacing = 8 };
        coreHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        coreHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        coreHeader.Children.Add(new TextBlock { Text = "核心外观", FontSize = 17, VerticalAlignment = VerticalAlignment.Center });
        var resetAppearance = new Button { Content = "恢复默认外观参数", Padding = new Thickness(8, 3, 8, 3) };
        ToolTipService.SetToolTip(resetAppearance,
            $"描边 0 px、扩散半径 {PluginData.DefaultGlowBlurRadius:0.#} px、强度 {PluginData.DefaultGlowIntensity * 100:0}%；不改配色和开关。");
        Grid.SetColumn(resetAppearance, 1);
        coreHeader.Children.Add(resetAppearance);
        core.Children.Add(coreHeader);
        AddToggle(core, "启用封面高光", _data.Enabled, value => _data.Enabled = value);
        AddToggle(core, "启用渐变", _data.EnableGradient, value => _data.EnableGradient = value);
        AddToggle(core, "启用悬停动态光效", _data.EnableHoverEffects, value => _data.EnableHoverEffects = value);
        var border = AddNumber(core, "普通外扩描边", _data.BorderThickness, 0, PluginData.MaxBorderThickness, 0.5, value => _data.BorderThickness = value, "px");
        var favoriteBorder = AddNumber(core, "收藏外扩描边", _data.FavoriteBorderThickness, 0, PluginData.MaxBorderThickness, 0.5, value => _data.FavoriteBorderThickness = value, "px");
        var strength = AddNumber(core, "外光晕柔光强度", _data.OuterGlowIntensity * 100, 0, 100, 5,
            value => _data.OuterGlowIntensity = value / 100, "%");
        var radius = AddNumber(core, "外光晕扩散半径", _data.OuterGlowBlurRadius, 0, PluginData.MaxGlowBlurRadius, 0.5,
            value => _data.OuterGlowBlurRadius = value, "px");
        resetAppearance.Click += async (_, _) =>
        {
            resetting = true;
            try
            {
                border.Value = _data.BorderThickness = defaults.BorderThickness;
                favoriteBorder.Value = _data.FavoriteBorderThickness = defaults.FavoriteBorderThickness;
                _data.OuterGlowIntensity = defaults.OuterGlowIntensity;
                strength.Value = defaults.OuterGlowIntensity * 100;
                radius.Value = _data.OuterGlowBlurRadius = defaults.OuterGlowBlurRadius;
            }
            finally { resetting = false; }
            await PersistAsync();
        };
        AddFavoriteStarRow();
        panel.Children.Add(core);

        var colors = new StackPanel { Spacing = 4 };
        var colorHeader = new Grid { ColumnSpacing = 8 };
        colorHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        colorHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        colorHeader.Children.Add(new TextBlock { Text = "状态与收藏配色定制", FontSize = 17, VerticalAlignment = VerticalAlignment.Center });
        var reset = new Button { Content = "恢复默认配色", Padding = new Thickness(8, 3, 8, 3) };
        ToolTipService.SetToolTip(reset, "恢复六组颜色；保留各项开关、外观参数和收藏名单。");
        Grid.SetColumn(reset, 1);
        colorHeader.Children.Add(reset);
        colors.Children.Add(new TextBlock { Text = "启用后按主色 → 尾色（收藏为三段）显示；关闭渐变时只使用主色。", FontSize = 12, TextWrapping = TextWrapping.Wrap });

        AddStyleRow(colors, "在玩", _data.Playing, defaults.Playing);
        AddStyleRow(colors, "玩过", _data.Played, defaults.Played);
        AddStyleRow(colors, "想玩", _data.WantToPlay, defaults.WantToPlay);
        AddStyleRow(colors, "搁置", _data.Shelved, defaults.Shelved);
        AddStyleRow(colors, "抛弃", _data.Abandoned, defaults.Abandoned);
        AddStyleRow(colors, "特别收藏", _data.Favorite, defaults.Favorite);
        panel.Children.Add(new Expander { Header = colorHeader, Content = colors, IsExpanded = false });

        var filter = new StackPanel { Spacing = 3 };
        var onlyFavorites = new ToggleSwitch { IsOn = _data.FilterFavoritesOnly, OnContent = "开", OffContent = "关" };
        AddToggleRow(filter, FavoriteFilterLabel, onlyFavorites);
        _favoriteFilterToggles.RemoveAll(reference => !reference.TryGetTarget(out _));
        _favoriteFilterToggles.Add(new WeakReference<ToggleSwitch>(onlyFavorites));
        onlyFavorites.Toggled += async (_, _) =>
        {
            if (!_syncingFavoriteFilterControls)
                await SetFavoriteFilterAsync(onlyFavorites.IsOn);
        };
        var filterExpander = new Expander { Header = "特别收藏筛选", Content = filter, IsExpanded = false };
        panel.Children.Add(filterExpander);

        reset.Click += async (_, _) => await ResetPaletteAsync(resetColorEditors);

        return panel;

        void AddFavoriteStarRow()
        {
            (FavoriteStarStyle Style, string Label)[] choices =
            [
                (FavoriteStarStyle.GlassCircle, "暗玻圆标"),
                (FavoriteStarStyle.CornerFold, "鎏金折角"),
                (FavoriteStarStyle.SoftHaloStar, "悬浮星芒")
            ];
            var toggle = new ToggleSwitch { IsOn = _data.ShowFavoriteStar, OnContent = "开", OffContent = "关" };
            var picker = new ComboBox { MinWidth = 156, IsEnabled = toggle.IsOn, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(toggle, "显示收藏星标");
            AutomationProperties.SetName(picker, "收藏星标样式");
            foreach (var choice in choices) picker.Items.Add(choice.Label);
            picker.SelectedIndex = Math.Max(0, Array.FindIndex(choices, choice => choice.Style == _data.FavoriteStarStyle));

            var row = new Grid { ColumnSpacing = 8, MinHeight = 34 };
            row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new TextBlock { Text = "显示收藏星标", VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
            Grid.SetColumn(toggle, 2);
            Grid.SetColumn(picker, 1);
            row.Children.Add(picker);
            row.Children.Add(toggle);
            row.SizeChanged += (_, e) =>
            {
                // 仅在窄窗口换行，正常设置宽度保持同一行。
                var narrow = e.NewSize.Width < 342;
                Grid.SetRow(picker, narrow ? 1 : 0);
                Grid.SetColumn(picker, narrow ? 0 : 1);
                Grid.SetColumnSpan(picker, narrow ? 3 : 1);
            };
            core.Children.Add(row);

            toggle.Toggled += async (_, _) =>
            {
                picker.IsEnabled = toggle.IsOn;
                if (_data.ShowFavoriteStar == toggle.IsOn) return;
                _data.ShowFavoriteStar = toggle.IsOn;
                await PersistAsync(starsOnly: true);
            };
            picker.SelectionChanged += async (_, _) =>
            {
                if (!toggle.IsOn || picker.SelectedIndex < 0) return;
                var selected = choices[picker.SelectedIndex].Style;
                if (_data.FavoriteStarStyle == selected) return;
                _data.FavoriteStarStyle = selected;
                await PersistAsync(starsOnly: true);
            };
        }

        async Task ResetPaletteAsync(IEnumerable<Action> editors)
        {
            resetting = true;
            try
            {
                foreach (var resetEditor in editors) resetEditor();
            }
            finally { resetting = false; }
            RefreshPreviews();
            await PersistAsync();
        }

        void AddToggle(Panel target, string title, bool initial, Action<bool> set)
        {
            var toggle = new ToggleSwitch
            {
                IsOn = initial,
                OnContent = "开",
                OffContent = "关",
                HorizontalAlignment = HorizontalAlignment.Right
            };
            toggle.Toggled += async (_, _) =>
            {
                set(toggle.IsOn);
                RefreshPreviews();
                await PersistAsync();
            };
            AddToggleRow(target, title, toggle);
        }

        static void AddToggleRow(Panel target, string title, ToggleSwitch toggle)
        {
            toggle.HorizontalAlignment = HorizontalAlignment.Right;
            AutomationProperties.SetName(toggle, title);
            var row = new Grid { ColumnSpacing = 8, MinHeight = 34 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(toggle, 1);
            row.Children.Add(toggle);
            target.Children.Add(row);
        }

        Slider AddNumber(Panel target, string title, double initial, double min, double max, double step,
            Action<double> set, string suffix)
        {
            var slider = new Slider
            {
                Minimum = min,
                Maximum = max,
                StepFrequency = step,
                Value = initial,
                Width = 150
            };
            var readout = new TextBlock { MinWidth = 42, VerticalAlignment = VerticalAlignment.Center };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            row.Children.Add(slider);
            row.Children.Add(readout);
            void UpdateReadout() => readout.Text = slider.Value.ToString("0.#", CultureInfo.InvariantCulture) + suffix;
            UpdateReadout();
            slider.ValueChanged += async (_, _) =>
            {
                UpdateReadout();
                if (resetting) return;
                set(slider.Value);
                await PersistAsync();
            };
            var setting = new Grid { ColumnSpacing = 8, MinHeight = 40 };
            setting.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            setting.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            setting.Children.Add(new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(row, 1);
            setting.Children.Add(row);
            target.Children.Add(setting);
            return slider;
        }

        void AddStyleRow(Panel target, string title, HighlightStyleConfig style, HighlightStyleConfig defaultStyle)
        {
            // 所有控件保持同一行；颜色标题使用独立 TextBlock，避免 TextBox.Header/Description 把行撑成多行。
            var row = new Grid
            {
                MinHeight = 34,
                ColumnSpacing = 4,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            foreach (var width in new[] { 42, 70, 60, 30, 78, 30, 78, 30, 78 })
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width) });

            var preview = new Border
            {
                Width = 38,
                Height = 24,
                CornerRadius = new CornerRadius(5),
                VerticalAlignment = VerticalAlignment.Center
            };
            row.Children.Add(preview);
            AddCell(new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }, 1);

            var toggle = new ToggleSwitch
            {
                IsOn = style.Enabled,
                OnContent = null,
                OffContent = null,
                MinWidth = 0,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetName(toggle, $"启用{title}配色");
            AddCell(toggle, 2);

            AddCell(new TextBlock { Text = "主色:", VerticalAlignment = VerticalAlignment.Center }, 3);
            var start = AddColorBox(style.StartColor, defaultStyle.StartColor, value => style.StartColor = value);
            AddCell(start, 4);
            AddCell(new TextBlock { Text = "尾色:", VerticalAlignment = VerticalAlignment.Center }, 5);
            var end = AddColorBox(style.EndColor, defaultStyle.EndColor, value => style.EndColor = value);
            AddCell(end, 6);

            if (defaultStyle.MiddleColor is { } middle)
            {
                AddCell(new TextBlock { Text = "中色:", VerticalAlignment = VerticalAlignment.Center }, 7);
                AddCell(AddColorBox(style.MiddleColor ?? middle, middle, value => style.MiddleColor = value), 8);
            }

            toggle.Toggled += async (_, _) =>
            {
                style.Enabled = toggle.IsOn;
                RefreshPreviews();
                await PersistAsync();
            };
            refreshPreviews.Add(() =>
            {
                preview.Background = CreateHighlightBrush(style, _data.EnableGradient);
                preview.Opacity = _data.Enabled && style.Enabled ? 1 : 0.35;
            });
            refreshPreviews[^1]();
            target.Children.Add(row);

            void AddCell(FrameworkElement element, int column)
            {
                Grid.SetColumn(element, column);
                row.Children.Add(element);
            }

            TextBox AddColorBox(string initial, string defaultColor, Action<string> set)
            {
                var box = new TextBox
                {
                    Text = initial,
                    Width = 78,
                    Height = 30,
                    PlaceholderText = "#RRGGBB",
                    FontSize = 11,
                    Padding = new Thickness(3, 1, 3, 1),
                    VerticalContentAlignment = VerticalAlignment.Center
                };
                ToolTipService.SetToolTip(box, "格式：#RRGGBB");
                box.TextChanged += async (_, _) =>
                {
                    if (!HighlightStyleConfig.TryNormalizeHex(box.Text, out var valid))
                    {
                        box.BorderBrush = new SolidColorBrush(Colors.IndianRed);
                        return;
                    }
                    box.ClearValue(Control.BorderBrushProperty);
                    if (resetting) return;
                    set(valid);
                    RefreshPreviews();
                    await PersistAsync();
                };
                resetColorEditors.Add(() =>
                {
                    set(defaultColor);
                    box.Text = defaultColor;
                    box.ClearValue(Control.BorderBrushProperty);
                });
                return box;
            }
        }

        void RefreshPreviews()
        {
            foreach (var refresh in refreshPreviews) refresh();
        }

        void SetNotice(string text)
        {
            savedNotice.Text = text;
            savedNotice.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        async Task PersistAsync(bool starsOnly = false)
        {
            try
            {
                if (starsOnly) RefreshTrackedFavoriteBadges();
                else RefreshTrackedCards();
                await SaveSettingsAsync();
                SetNotice("");
            }
            catch (Exception exception)
            {
                SetNotice("设置未能保存，请重试。");
                _hostApi.Log(InfoBarSeverity.Warning, $"保存封面高光设置失败：{exception.Message}");
            }
        }
    }

    internal static Brush CreateHighlightBrush(HighlightStyleConfig style, bool gradient)
    {
        var start = ParseColor(style.StartColor);
        if (!gradient) return new SolidColorBrush(start);

        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0), EndPoint = new Point(1, 1),
            MappingMode = BrushMappingMode.RelativeToBoundingBox
        };
        brush.GradientStops.Add(new GradientStop { Color = start, Offset = 0.12 });
        if (style.MiddleColor is { } middle)
            brush.GradientStops.Add(new GradientStop { Color = ParseColor(middle), Offset = 0.5 });
        brush.GradientStops.Add(new GradientStop { Color = ParseColor(style.EndColor), Offset = 0.88 });
        return brush;
    }

    private static Color ParseColor(string hex) =>
        HighlightStyleConfig.TryNormalizeHex(hex, out var normalized)
            ? Color.FromArgb(255,
                byte.Parse(normalized.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                byte.Parse(normalized.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                byte.Parse(normalized.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture))
            : Colors.Transparent;
}
