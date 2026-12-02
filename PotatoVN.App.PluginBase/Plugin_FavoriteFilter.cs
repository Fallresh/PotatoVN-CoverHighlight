using System;
using System.Collections.ObjectModel;
using System.Reflection;
using System.Threading.Tasks;
using GalgameManager.WinApp.Base.Models.Filters;
using HarmonyLib;

namespace PotatoVN.App.PluginBase;

public partial class Plugin
{
    private ObservableCollection<FilterBase>? _nativeFilters;
    private FieldInfo? _homeFilterServiceField;
    private object? _favoriteFilterService;
    private int _favoriteMutationDepth;

    private bool OnHomeFilterPage => _homeType is not null && _navigationFrame?.Content?.GetType() == _homeType;

    // Installed 1.10.2.0 signatures only. Read the live list; only use the public API to change it.
    private void InstallFavoriteFilterHooks(Assembly host, Harmony harmony)
    {
        var filterService = host.GetType("GalgameManager.Services.FilterService", true)!;
        var homeViewModel = host.GetType("GalgameManager.ViewModels.HomeViewModel", true)!;
        _homeFilterServiceField = RequireField(homeViewModel, "_filterService");
        _favoriteFilterService = RequireField(_hostApi.GetType(), "_filterService").GetValue(_hostApi);
        if (_favoriteFilterService?.GetType() != filterService ||
            filterService.GetField("Filters")?.GetValue(_favoriteFilterService) is not ObservableCollection<FilterBase> filters)
            throw new InvalidOperationException("找不到 1.10.2.0 宿主活动过滤列表。");
        _nativeFilters = filters;

        Patch(filterService, "RemoveFilter", [typeof(FilterBase)], nameof(BeforeNativeFilterRemoval));
        Patch(filterService, "ClearFilters", [], nameof(AfterNativeFilterReset), postfix: true);
        Patch(homeViewModel, "OnNavigatedTo", [typeof(object)], nameof(BeforeHomeNavigation));
        Patch(homeViewModel, "HandleFilterChanged", [], nameof(BeforeHomeFilterRefresh));
        Patch(homeViewModel, "ClearAllFilters", [], nameof(AfterHomeClearFilters), postfix: true);

        void Patch(Type type, string name, Type[] parameters, string callback, bool postfix = false)
        {
            var method = type.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null, parameters, null);
            if (method?.ReturnType != typeof(void)) throw new MissingMethodException(type.FullName, name);
            var hook = new HarmonyMethod(typeof(Plugin).GetMethod(callback, BindingFlags.Static | BindingFlags.NonPublic)!);
            if (postfix) harmony.Patch(method, postfix: hook);
            else harmony.Patch(method, prefix: hook);
        }
    }

    private static void BeforeNativeFilterRemoval(object __instance, FilterBase __0)
    {
        if (_owner is not { } owner) return;
        owner.Safely("同步原生收藏过滤移除", () =>
        {
            if (!ReferenceEquals(__instance, owner._favoriteFilterService) || !ReferenceEquals(__0, owner._favoriteFilter) ||
                !owner.OnHomeFilterPage || !owner.HasOwnFavoriteFilter) return;
            if (owner.CanReconcileFavoriteFilter && owner._data.FilterFavoritesOnly)
                _ = owner.SetFavoriteFilterIntentAsync(false, apply: false);
        });
    }

    private static void AfterNativeFilterReset(object __instance)
    {
        if (_owner is not { } owner) return;
        owner.Safely("核对迟到的宿主过滤清理", () =>
        {
            // Fallback if Home has not yet subscribed to OnFilterChanged.
            if (ReferenceEquals(__instance, owner._favoriteFilterService) && owner.OnHomeFilterPage)
                owner.RestoreFavoriteFilterOnUi();
        });
    }

    private static void BeforeHomeNavigation(object __instance) => BeforeHomeFilterRefresh(__instance);

    private static void BeforeHomeFilterRefresh(object __instance)
    {
        if (_owner is not { } owner) return;
        owner.Safely("刷新列表前恢复收藏筛选", () =>
        {
            if (owner.OnHomeFilterPage && owner.UsesFavoriteFilterService(__instance)) owner.RestoreFavoriteFilterOnUi();
        });
    }

    private static void AfterHomeClearFilters(object __instance)
    {
        if (_owner is not { } owner) return;
        owner.Safely("同步原生清除全部过滤", () =>
        {
            if (owner.CanReconcileFavoriteFilter && owner.OnHomeFilterPage && owner.UsesFavoriteFilterService(__instance) &&
                owner._data.FilterFavoritesOnly)
                _ = owner.SetFavoriteFilterIntentAsync(false);
        });
    }

    private bool UsesFavoriteFilterService(object viewModel) => _favoriteFilterService is not null &&
        ReferenceEquals(_homeFilterServiceField?.GetValue(viewModel), _favoriteFilterService);

    private bool HasOwnFavoriteFilter => _nativeFilters?.Contains(_favoriteFilter) == true;
    private bool CanReconcileFavoriteFilter => !_uninstalling && _unpatch is not null && _nativeFilters is not null &&
        _favoriteMutationDepth == 0;

    // In 1.10.2.0 the adapter executes Add/Delete inline on the UI thread. Hold this guard through
    // synchronous native notifications so refresh/removal cannot be mistaken for user intent or recurse.
    private void MutateFavoriteFilter(Action mutation)
    {
        _favoriteMutationDepth++;
        try { mutation(); }
        finally { _favoriteMutationDepth--; }
    }

    private void RestoreFavoriteFilterOnUi()
    {
        if (CanReconcileFavoriteFilter && _data.FilterFavoritesOnly && !HasOwnFavoriteFilter)
            MutateFavoriteFilter(() => _hostApi.AddFilter(_favoriteFilter));
    }

    private void RefreshFavoriteFilterOnUi()
    {
        if (!CanReconcileFavoriteFilter || !_data.FilterFavoritesOnly) return;
        if (!HasOwnFavoriteFilter)
        {
            if (OnHomeFilterPage) RestoreFavoriteFilterOnUi();
            return;
        }
        MutateFavoriteFilter(() =>
        {
            _hostApi.DeleteFilter(_favoriteFilter);
            _hostApi.AddFilter(_favoriteFilter);
        });
    }

    // This flag is the user's intent, not a mirror of a possibly empty host list during navigation.
    private async Task SetFavoriteFilterIntentAsync(bool enabled, bool apply = true)
    {
        if (!CanReconcileFavoriteFilter) return;
        var changed = _data.FilterFavoritesOnly != enabled;
        _data.FilterFavoritesOnly = enabled;
        try
        {
            if (apply)
            {
                if (enabled)
                {
                    if (changed && !HasOwnFavoriteFilter) _favoriteFilter.Revert = false;
                    RestoreFavoriteFilterOnUi();
                }
                else if (HasOwnFavoriteFilter)
                    MutateFavoriteFilter(() => _hostApi.DeleteFilter(_favoriteFilter));
            }
        }
        catch (Exception exception) { LogHighlight("操作特别收藏筛选失败", exception); }
        Safely("同步特别收藏筛选开关", SyncFavoriteFilterControls);
        if (!changed) return;
        try { await SaveSettingsAsync(); }
        catch (Exception exception) { LogHighlight("保存特别收藏筛选意图失败", exception); }
    }
}
