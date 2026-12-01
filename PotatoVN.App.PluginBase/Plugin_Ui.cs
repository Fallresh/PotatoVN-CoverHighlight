using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using PotatoVN.App.PluginBase.Controls.Prefabs;
using PotatoVN.App.PluginBase.Models;
using Windows.Foundation;
using Windows.UI;

namespace PotatoVN.App.PluginBase;

public partial class Plugin
{
    public FrameworkElement CreateSettingUi()
    {
        var panel = new StdStackPanel { Padding = new Thickness(12, 4, 12, 12) };
        AddText("封面高光与特别收藏", 22);
        AddText("P3 设置预览：设置会保存，但此版本不会修改游戏卡片、右键菜单或宿主筛选。", 14);

        var savedNotice = new TextBlock { TextWrapping = TextWrapping.Wrap };
        if (_recoveredFromInvalidJson)
            savedNotice.Text = "原设置无法读取，当前显示默认值。编辑并保存前不会覆盖原数据。";
        panel.Children.Add(savedNotice);

        var refreshPreviews = new List<Action>();
        var resetColorEditors = new List<Action>();
        var resetting = false;

        AddText("外观", 18);
        AddToggle("启用封面高光", "外观总开关，关闭后不使用高光或星标。", _data.Enabled,
            value => _data.Enabled = value);
        AddToggle("启用渐变", "对角渐变；关闭后改用主色。", _data.EnableGradient,
            value => _data.EnableGradient = value);
        AddNumber("普通边框粗细", "范围 1–8 像素（有效像素）。", _data.BorderThickness, 1, 8, 0.5,
            value => _data.BorderThickness = value);
        AddNumber("收藏边框粗细", "范围 1–8 像素（有效像素）。", _data.FavoriteBorderThickness, 1, 8, 0.5,
            value => _data.FavoriteBorderThickness = value);
        AddNumber("内侧柔光强度", "0% 关闭，100% 为最强。", _data.InnerGlowIntensity * 100, 0, 100, 5,
            value => _data.InnerGlowIntensity = value / 100);
        AddToggle("显示收藏星标", "独立控制特别收藏的角落星标。", _data.ShowFavoriteStar,
            value => _data.ShowFavoriteStar = value);

        AddText("特别收藏筛选", 18);
        AddToggle("仅看特别收藏", "保存设置；P4 接入原生筛选后生效。", _data.FilterFavoritesOnly,
            value => _data.FilterFavoritesOnly = value);
        AddToggle("显示侧边栏快捷筛选按钮", "预留选项；P3 不注册按钮。", _data.ShowFavoriteSidebarButton,
            value => _data.ShowFavoriteSidebarButton = value);

        AddText("配色与预览", 18);
        AddText("请输入 #RRGGBB（例如 #38BDF8）。有效颜色即时保存；禁用样式后保留配色。", 14);
        var reset = new Button { Content = "恢复 VNDB 默认配色", HorizontalAlignment = HorizontalAlignment.Left };
        reset.Click += async (_, _) =>
        {
            resetting = true;
            try
            {
                foreach (var resetEditor in resetColorEditors) resetEditor();
            }
            finally
            {
                resetting = false;
            }
            RefreshPreviews();
            await PersistAsync();
        };
        panel.Children.Add(reset);

        var defaults = new PluginData();
        AddStyle("在玩", _data.Playing, defaults.Playing);
        AddStyle("玩过", _data.Played, defaults.Played);
        AddStyle("想玩", _data.WantToPlay, defaults.WantToPlay);
        AddStyle("搁置", _data.Shelved, defaults.Shelved);
        AddStyle("抛弃", _data.Abandoned, defaults.Abandoned);
        AddStyle("特别收藏", _data.Favorite, defaults.Favorite);

        return panel;

        void AddText(string text, double size) => panel.Children.Add(new TextBlock
        {
            Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap
        });

        void AddToggle(string title, string subtitle, bool initial, Action<bool> set)
        {
            var toggle = new ToggleSwitch { IsOn = initial, OnContent = "开", OffContent = "关" };
            toggle.Toggled += async (_, _) =>
            {
                set(toggle.IsOn);
                RefreshPreviews();
                await PersistAsync();
            };
            panel.Children.Add(new StdSetting(title, subtitle, toggle));
        }

        void AddNumber(string title, string subtitle, double initial, double min, double max, double step,
            Action<double> set)
        {
            var slider = new Slider { Minimum = min, Maximum = max, StepFrequency = step, Value = initial, Width = 144 };
            var readout = new TextBlock();
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(slider);
            row.Children.Add(readout);
            UpdateReadout();
            slider.ValueChanged += async (_, _) =>
            {
                UpdateReadout();
                set(slider.Value);
                await PersistAsync();
            };
            panel.Children.Add(new StdSetting(title, subtitle, row));

            void UpdateReadout() => readout.Text = slider.Value.ToString("0.#", CultureInfo.InvariantCulture) +
                (max == 100 ? "%" : " px");
        }

        void AddStyle(string title, HighlightStyleConfig style, HighlightStyleConfig defaultStyle)
        {
            var preview = new Border
            {
                Width = 32, Height = 32, CornerRadius = new CornerRadius(5),
                VerticalAlignment = VerticalAlignment.Center
            };
            var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            header.Children.Add(preview);
            header.Children.Add(new TextBlock { Text = title, FontSize = 17, VerticalAlignment = VerticalAlignment.Center });
            panel.Children.Add(header);
            void UpdatePreview()
            {
                preview.Background = CreateHighlightBrush(style, _data.EnableGradient);
                preview.Opacity = _data.Enabled && style.Enabled ? 1 : 0.35;
            }
            refreshPreviews.Add(UpdatePreview);
            UpdatePreview();
            AddToggle("启用「" + title + "」高光", "", style.Enabled, value => style.Enabled = value);
            AddColor("主色", style.StartColor, defaultStyle.StartColor, value => style.StartColor = value);
            if (defaultStyle.MiddleColor is { } middle)
                AddColor("金属高光色", style.MiddleColor ?? middle, middle, value => style.MiddleColor = value);
            AddColor("渐变尾色", style.EndColor, defaultStyle.EndColor, value => style.EndColor = value);
        }

        void AddColor(string title, string initial, string defaultColor, Action<string> set)
        {
            var input = new TextBox { Text = initial, Width = 124, PlaceholderText = "#RRGGBB" };
            var setting = new StdSetting(title, "", input);
            panel.Children.Add(setting);
            input.TextChanged += async (_, _) =>
            {
                if (!HighlightStyleConfig.TryNormalizeHex(input.Text, out var valid))
                {
                    setting.Description = "无效 HEX，请使用 #RRGGBB；未保存。";
                    return;
                }
                setting.Description = "";
                if (resetting) return;
                set(valid);
                RefreshPreviews();
                await PersistAsync();
            };
            resetColorEditors.Add(() =>
            {
                set(defaultColor);
                input.Text = defaultColor;
                setting.Description = "";
            });
        }

        void RefreshPreviews()
        {
            foreach (var refresh in refreshPreviews) refresh();
        }

        async Task PersistAsync()
        {
            try
            {
                await SaveSettingsAsync();
                savedNotice.Text = _uninstalling ? "" : "设置已保存。";
            }
            catch (Exception exception)
            {
                savedNotice.Text = "设置未能保存，请重试。";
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
        brush.GradientStops.Add(new GradientStop { Color = start, Offset = 0 });
        if (style.MiddleColor is { } middle)
            brush.GradientStops.Add(new GradientStop { Color = ParseColor(middle), Offset = 0.5 });
        brush.GradientStops.Add(new GradientStop { Color = ParseColor(style.EndColor), Offset = 1 });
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
