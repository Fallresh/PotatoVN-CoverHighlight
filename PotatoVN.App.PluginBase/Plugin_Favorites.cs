using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using GalgameManager.Models;
using GalgameManager.WinApp.Base.Models.Filters;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace PotatoVN.App.PluginBase;

public partial class Plugin
{
    private readonly ConditionalWeakTable<MenuFlyout, FavoriteMenu> _favoriteMenus = new();
    private readonly FavoriteFilter _favoriteFilter = new();
    private readonly List<WeakReference<ToggleSwitch>> _favoriteFilterToggles = new();
    private bool _syncingFavoriteFilterControls;

    private sealed class FavoriteFilter : FilterBase
    {
        private HashSet<Guid> _uuids = [];
        public override string Name => "特别收藏";
        protected override string SuggestName => Name;
        public override bool Apply(Galgame galgame) => Volatile.Read(ref _uuids).Contains(galgame.Uuid);
        public void Publish(IEnumerable<Guid> uuids) => Volatile.Write(ref _uuids, new HashSet<Guid>(uuids));
    }

    private void AttachFavoriteMenu(PageState page)
    {
        if (page.FavoriteFlyout is not { } flyout || _favoriteMenus.TryGetValue(flyout, out _)) return;
        var state = new FavoriteMenu(this, page, flyout);
        _favoriteMenus.Add(flyout, state);
        flyout.Opening += state.Opening;
    }

    private void DetachFavoriteMenu(MenuFlyout flyout)
    {
        if (!_favoriteMenus.TryGetValue(flyout, out var state)) return;
        _favoriteMenus.Remove(flyout);
        Safely("解绑收藏菜单 Opening", () => flyout.Opening -= state.Opening);
        Safely("解绑收藏菜单 Click", () => state.Item.Click -= state.Click);
        Safely("移除收藏菜单项", () => flyout.Items.Remove(state.Item));
    }

    private sealed class FavoriteMenu(Plugin owner, PageState page, MenuFlyout flyout)
    {
        public MenuFlyoutItem Item { get; } = new() { Icon = new SymbolIcon(Symbol.Favorite) };
        private Guid _openedUuid;
        private WeakReference<FrameworkElement>? _openedTarget;
        private bool _clickAttached;

        private Galgame? CurrentGame(FrameworkElement? target)
        {
            if (owner._uninstalling || !page.IsActive || !page.IsCurrent || target is null ||
                !ReferenceEquals(target.ContextFlyout, flyout) || target.DataContext is not Galgame game || game.Uuid == Guid.Empty)
                return null;
            // The allowed flyout must also belong to a live card on this page; reject detached/recycled targets.
            for (DependencyObject? node = target; node is not null; node = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(node))
            {
                if (node is not FrameworkElement element) continue;
                if ((page.Cards.TryGetValue(element, out var slot) || page.Roots.TryGetValue(element, out slot)) &&
                    slot.Card is { } card)
                    return slot.IsCurrent && ReferenceEquals(slot.Expected, game) && slot.Uuid == game.Uuid &&
                        ReferenceEquals(page.CurrentItem(slot.Root), game) &&
                        ReferenceEquals(card.GetValue(owner._cardGalgameProperty!), game) ? game : null;
                if (ReferenceEquals(node, page.Page)) break;
            }
            return null;
        }

        public void Opening(object? sender, object args) => owner.Safely("准备特别收藏菜单", () =>
        {
            _openedUuid = Guid.Empty;
            _openedTarget = null;
            var target = flyout.Target;
            if (!ReferenceEquals(sender, flyout) || CurrentGame(target) is not { } game)
            {
                flyout.Items.Remove(Item);
                return;
            }
            _openedTarget = new WeakReference<FrameworkElement>(target!);
            _openedUuid = game.Uuid;
            Item.Text = owner._data.FavoriteGameUuids.Contains(game.Uuid) ? "取消特别收藏" : "加入特别收藏";
            if (!_clickAttached)
            {
                Item.Click += Click;
                _clickAttached = true;
            }
            if (!flyout.Items.Contains(Item)) flyout.Items.Add(Item);
        });

        public async void Click(object sender, RoutedEventArgs args)
        {
            var uuid = _openedUuid;
            var target = _openedTarget;
            _openedUuid = Guid.Empty;
            _openedTarget = null;
            try
            {
                if (uuid == Guid.Empty || !ReferenceEquals(sender, Item) || target is null ||
                    !target.TryGetTarget(out var element) || !ReferenceEquals(flyout.Target, element) ||
                    CurrentGame(element)?.Uuid != uuid) return;
                await owner.ToggleFavoriteAsync(uuid);
            }
            catch (Exception exception)
            {
                owner.LogHighlight("切换特别收藏失败", exception);
            }
        }
    }

    private async Task ToggleFavoriteAsync(Guid uuid)
    {
        if (_uninstalling || _unpatch is null || uuid == Guid.Empty) return;
        if (!_data.FavoriteGameUuids.Remove(uuid)) _data.FavoriteGameUuids.Add(uuid);
        _favoriteFilter.Publish(_data.FavoriteGameUuids);
        RefreshTrackedCards(uuid);
        Safely("刷新收藏筛选", RefreshFavoriteFilterOnUi);
        try { await SaveSettingsAsync(); }
        catch (Exception exception)
        {
            LogHighlight("保存特别收藏失败", exception);
            if (!_uninstalling) _hostApi.Info(InfoBarSeverity.Warning, "特别收藏未保存", "本次切换已在内存生效，请稍后重试保存。");
        }
    }

    private void StartFavoriteFeatures()
    {
        _favoriteFilter.Publish(_data.FavoriteGameUuids);
        RestoreFavoriteFilterOnUi();
        SyncFavoriteFilterControls();
    }

    private void StopFavoriteFeatures()
    {
        foreach (var (flyout, _) in _favoriteMenus.ToArray()) DetachFavoriteMenu(flyout);
        if (HasOwnFavoriteFilter)
            Safely("移除本插件的活动筛选", () => MutateFavoriteFilter(() => _hostApi.DeleteFilter(_favoriteFilter)));
        _nativeFilters = null;
        _favoriteFilterService = null;
        _homeFilterServiceField = null;
    }

    private void SyncFavoriteFilterControls()
    {
        _syncingFavoriteFilterControls = true;
        try
        {
            _favoriteFilterToggles.RemoveAll(reference => !reference.TryGetTarget(out _));
            foreach (var reference in _favoriteFilterToggles)
                if (reference.TryGetTarget(out var toggle) && toggle.IsOn != _data.FilterFavoritesOnly)
                    toggle.IsOn = _data.FilterFavoritesOnly;
            foreach (var (_, page) in _pages.ToArray())
                page.Overflow?.Update(_data.FilterFavoritesOnly);
        }
        finally { _syncingFavoriteFilterControls = false; }
    }
}
