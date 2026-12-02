using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace PotatoVN.App.PluginBase;

public partial class Plugin
{
    private const string FavoriteOverflowId = "PotatoVN.CoverHighlight.736a6a15-d3e3-4706-be18-4e9a9deaa149.FavoriteOverflow";
    private const string FavoriteFilterLabel = "仅看特别收藏";
    private FieldInfo? _homeBindingsField;
    private FieldInfo? _displayVirtualGameCommandField;

    private void ResolveFavoriteOverflowAnchor(Type homeType) => Safely("定位游戏页折叠菜单绑定", () =>
    {
        _homeBindingsField = RequireField(homeType, "Bindings");
        var bindingsType = RequireNestedType(homeType, "HomePage_obj1_Bindings");
        _displayVirtualGameCommandField = RequireField(bindingsType, "obj95");
        if (_displayVirtualGameCommandField.FieldType != typeof(AppBarToggleButton))
            _displayVirtualGameCommandField = null;
    });

    private void AttachFavoriteOverflow(PageState page)
    {
        if (!page.IsCurrent || page.Grid is null || page.Overflow is not null || _uninstalling ||
            _homeBindingsField?.GetValue(page.Page) is not { } bindings ||
            _displayVirtualGameCommandField?.GetValue(bindings) is not AppBarToggleButton nativeToggle ||
            FindVisual(page.Page, node => node is CommandBar bar && bar.SecondaryCommands.Contains(nativeToggle)) is not CommandBar commandBar)
            return;

        // A stable tag scopes cleanup to this plugin, even across AssemblyLoadContext changes.
        // The normal dev reload first awaits the old instance's OnUninstallAsync.
        foreach (var existing in commandBar.SecondaryCommands.OfType<AppBarToggleButton>().ToArray())
            if (existing.Tag is string id && id == FavoriteOverflowId)
                commandBar.SecondaryCommands.Remove(existing);

        var entry = new FavoriteOverflow(page, commandBar);
        page.Overflow = entry;
        try { entry.Attach(); }
        catch
        {
            DetachFavoriteOverflow(page);
            throw;
        }
    }

    private static void DetachFavoriteOverflow(PageState page)
    {
        if (page.Overflow is not { } entry) return;
        page.Overflow = null;
        entry.Detach();
    }

    private Task SetFavoriteFilterAsync(bool enabled) => SetFavoriteFilterIntentAsync(enabled);

    private sealed class FavoriteOverflow(PageState page, CommandBar bar)
    {
        private readonly AppBarToggleButton _item = new()
        {
            Label = FavoriteFilterLabel, Icon = new SymbolIcon(Symbol.Favorite), Tag = FavoriteOverflowId,
            IsChecked = page.Owner._data.FilterFavoritesOnly
        };

        private bool IsCurrent => page.IsCurrent && ReferenceEquals(page.Overflow, this) && bar.SecondaryCommands.Contains(_item);

        public void Attach()
        {
            AutomationProperties.SetAutomationId(_item, FavoriteOverflowId);
            _item.Click += Clicked;
            bar.SecondaryCommands.Add(_item);
        }

        public void Detach()
        {
            // Unsubscribe in separate guards so failure in one cleanup does not skip any of the others.
            page.Owner.Safely("解绑收藏筛选命令", () => _item.Click -= Clicked);
            page.Owner.Safely("移除折叠菜单收藏筛选命令", () => bar.SecondaryCommands.Remove(_item));
        }

        public void Update(bool enabled)
        {
            if (_item.IsChecked != enabled) _item.IsChecked = enabled;
        }

        private void Clicked(object sender, RoutedEventArgs args)
        {
            // ToggleButton first updates IsChecked, then raises Click. Programmatic IsChecked writes never raise Click.
            if (IsCurrent && page.IsActive && !page.Owner._syncingFavoriteFilterControls)
                _ = page.Owner.SetFavoriteFilterAsync(_item.IsChecked == true);
        }
    }
}
