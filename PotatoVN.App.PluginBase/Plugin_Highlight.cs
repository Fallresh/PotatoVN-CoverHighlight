using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Threading.Tasks;
using GalgameManager.Enums;
using GalgameManager.Models;
using HarmonyLib;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using PotatoVN.App.PluginBase.Models;

namespace PotatoVN.App.PluginBase;

public partial class Plugin
{
    private const string HarmonyId = "potatovn.coverhighlight.736a6a15-d3e3-4706-be18-4e9a9deaa149";
    private const string HomePageName = "GalgameManager.Views.HomePage";
    private const string LibraryPageName = "GalgameManager.Views.LibraryPage";
    private const string CardName = "GalgameManager.Views.Prefab.GalgamePrefab";
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private static Plugin? _owner;
    private Action? _unpatch;
    private Type? _homeType;
    private Type? _libraryType;
    private Type? _cardType;
    private FieldInfo? _homeGridField;
    private FieldInfo? _homeFlyoutField;
    private FieldInfo? _libraryFlyoutField;
    private Decoration? _hoveredDecoration;
    private FieldInfo? _libraryBindingsField;
    private FieldInfo? _libraryRepeaterField;
    private FieldInfo? _coverField;
    private DependencyProperty? _cardGalgameProperty;
    private Frame? _navigationFrame;
    private INotifyPropertyChanged? _hostPluginEntry;
    private PropertyInfo? _hostPluginEnabled;
    // 宿主仍持有页面/卡片时保留状态；宿主淘汰后不因插件跟踪而继续存活。
    private readonly ConditionalWeakTable<Page, PageState> _pages = new();
    private readonly ConditionalWeakTable<FrameworkElement, Decoration> _decorations = new();
    private readonly HashSet<PlayTypeWatch> _modelWatches = new();
    private int _watchSweepCountdown = 128;

    private void InitializeHighlightHooks()
    {
        var adapter = _hostApi.GetType();
        // 1.10.2.0 停用不会执行 IPlugin.OnUninstallAsync。只观察宿主包装的本插件实例，不改宿主状态。
        if (adapter.FullName == "GalgameManager.Services.PluginService+PotatoVnApiHost")
        {
            var entryField = adapter.GetField("<plugin>P", PrivateInstance);
            if (entryField?.GetValue(_hostApi) is INotifyPropertyChanged entry &&
                entry.GetType().FullName == "GalgameManager.Models.PluginX" &&
                entry.GetType().GetProperty("Plugin")?.GetValue(entry) is object instance && ReferenceEquals(instance, this))
            {
                _hostPluginEntry = entry;
                _hostPluginEnabled = entry.GetType().GetProperty("Enable");
                entry.PropertyChanged += HostPluginChanged;
            }
        }
        if (_hostPluginEntry is null || _hostPluginEnabled?.PropertyType != typeof(bool))
            throw new InvalidOperationException("未找到 1.10.2.0 插件停用通知，未启用封面 Hook。");
        SyncHostEnable();
    }

    private void HostPluginChanged(object? sender, PropertyChangedEventArgs args) => DispatchUi(() =>
    {
        if (ReferenceEquals(sender, _hostPluginEntry) && args.PropertyName == "Enable") SyncHostEnable();
    });

    private void SyncHostEnable()
    {
        if (_hostPluginEnabled?.GetValue(_hostPluginEntry) is not true)
        {
            StopHighlightHooksOnUi();
            return;
        }
        if (_unpatch is not null) return;
        try
        {
            InstallPageHooks();
            StartFavoriteFeatures();
        }
        catch (Exception exception)
        {
            LogHighlight("安装页面 Hook 失败", exception);
            StopHighlightHooksOnUi();
        }
    }

    private void InstallPageHooks()
    {
        var host = AssemblyLoadContext.Default.Assemblies.Single(a => a.GetName().Name == "GalgameManager");
        _homeType = host.GetType(HomePageName, true)!;
        _libraryType = host.GetType(LibraryPageName, true)!;
        _cardType = host.GetType(CardName, true)!;
        _homeGridField = RequireField(_homeType, "GridView");
        ResolveFavoriteOverflowAnchor(_homeType);
        _libraryBindingsField = RequireField(_libraryType, "Bindings");
        var libraryBindingsType = RequireNestedType(_libraryType, "LibraryPage_obj1_Bindings");
        _libraryRepeaterField = RequireField(libraryBindingsType, "obj22");
        _homeFlyoutField = RequireField(_homeType, "GalFlyout");
        _libraryFlyoutField = RequireField(libraryBindingsType, "obj3");
        _coverField = RequireField(_cardType, "ConnectedElement");
        _cardGalgameProperty = _cardType.GetField("GalgameProperty", BindingFlags.Static | BindingFlags.Public)?.GetValue(null) as DependencyProperty
            ?? throw new MissingFieldException(CardName, "GalgameProperty");

        var harmony = new Harmony(HarmonyId);
        if (AssemblyLoadContext.GetLoadContext(typeof(Harmony).Assembly) != AssemblyLoadContext.Default)
            throw new InvalidOperationException("0Harmony 不在宿主默认加载上下文，未安装补丁。");
        _unpatch = () => harmony.UnpatchAll(HarmonyId);
        _owner = this;
        var postfix = new HarmonyMethod(typeof(Plugin).GetMethod(nameof(PageConstructorPostfix), BindingFlags.Static | BindingFlags.NonPublic)!);
        foreach (var type in new[] { _homeType, _libraryType })
            harmony.Patch(type.GetConstructor(Type.EmptyTypes) ?? throw new MissingMethodException(type.FullName, ".ctor"), postfix: postfix);
        InstallFavoriteFilterHooks(host, harmony);
        DiscoverCurrentPage();
    }

    private static FieldInfo RequireField(Type type, string name) => type.GetField(name, PrivateInstance)
        ?? throw new MissingFieldException(type.FullName, name);

    private static Type RequireNestedType(Type type, string name) => type.GetNestedType(name, BindingFlags.NonPublic)
        ?? throw new TypeLoadException($"找不到 {type.FullName}+{name}。");

    private static void PageConstructorPostfix(object __instance)
    {
        var owner = _owner;
        try { owner?.DispatchUi(() => { if (__instance is Page page) owner.AttachPage(page); }); }
        catch (Exception exception) { owner?.LogHighlight("页面构造回调失败", exception); }
    }

    private void DiscoverCurrentPage()
    {
        if (_navigationFrame is not null || _hostApi.GetMainWindow()?.Content is not DependencyObject root) return;
        var shell = FindVisual(root, node => node.GetType().FullName == "GalgameManager.Views.ShellPage");
        if (shell is null) return;
        if (RequireField(shell.GetType(), "NavigationFrame").GetValue(shell) is not Frame frame) return;
        frame.Navigating += OnNavigating;
        frame.Navigated += OnNavigated;
        _navigationFrame = frame;
        if (frame.Content is Page page) AttachPage(page);
    }

    private void OnNavigating(object sender, NavigatingCancelEventArgs args) => Safely("暂停离页悬停", () =>
    {
        _hoveredDecoration?.CancelPointer();
        if (sender is not Frame frame || frame.Content is not Page page || !_pages.TryGetValue(page, out var state)) return;
        state.IsLeaving = true;
        // 导航被取消或失败时 Content 不变；下一次 UI 调度恢复当前页的核对，不动静态视觉。
        page.DispatcherQueue.TryEnqueue(() => Safely("恢复未离开的页面", () =>
        {
            if (!state.IsCurrent || !state.IsLeaving || !ReferenceEquals(frame.Content, page)) return;
            state.IsLeaving = false;
            state.Scan();
        }));
    });

    private void OnNavigated(object sender, NavigationEventArgs args) => DispatchUi(() =>
    {
        _hoveredDecoration?.CancelPointer();
        var current = _navigationFrame?.Content as Page;
        // Navigated 可能早于转场结束；不要拆除上一页（包括 WinUI 缓存页）的视觉层。
        if (current is null) return;
        if (current.GetType() == _homeType) RestoreFavoriteFilterOnUi();
        AttachPage(current);
        if (_pages.TryGetValue(current, out var state))
        {
            state.IsLeaving = false;
            state.Scan();
        }
    });

    private void AttachPage(Page page)
    {
        if (_unpatch is null || _pages.TryGetValue(page, out _)) return;
        var type = page.GetType();
        if (type != _homeType && type != _libraryType) return;
        var grid = type == _homeType ? _homeGridField!.GetValue(page) as GridView : null;
        var bindings = type == _libraryType ? _libraryBindingsField!.GetValue(page) : null;
        var repeater = bindings is null ? null : _libraryRepeaterField!.GetValue(bindings) as ItemsRepeater;
        if (grid is null && repeater is null) throw new InvalidOperationException("找不到白名单游戏容器。");
        var favoriteFlyout = (type == _homeType ? _homeFlyoutField!.GetValue(page) :
            _libraryFlyoutField!.GetValue(bindings)) as MenuFlyout;
        var state = new PageState(this, page, grid, repeater, favoriteFlyout);
        _pages.Add(page, state);
        try
        {
            AttachFavoriteMenu(state);
            Safely("追加游戏页收藏筛选", () => AttachFavoriteOverflow(state));
            page.Loaded += state.Loaded;
            if (grid is not null) grid.ContainerContentChanging += state.ContainerChanging;
            if (repeater is not null)
            {
                repeater.ElementPrepared += state.ElementPrepared;
                repeater.ElementClearing += state.ElementClearing;
            }
            if (state.IsActive) state.Scan();
        }
        catch
        {
            DetachPage(state);
            throw;
        }
    }

    private static DependencyObject? FindVisual(DependencyObject root, Func<DependencyObject, bool> match)
    {
        if (match(root)) return root;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var found = FindVisual(VisualTreeHelper.GetChild(root, i), match);
            if (found is not null) return found;
        }
        return null;
    }

    private void BindRoot(PageState page, FrameworkElement root, Galgame? expected, bool recycled = false)
    {
        // 暂时没有索引不是回收；真正的回收和已跟踪容器换绑不能被 IsLeaving 拦下。
        if (!page.IsCurrent || (expected is null && !recycled)) return;
        if (page.Roots.TryGetValue(root, out var tracked))
        {
            if (recycled) { Release(tracked); return; }
            NoteContainerBinding(tracked, expected);
            Probe(tracked);
            return;
        }
        if (expected is null || (page.Repeater is null && !page.IsActive && !root.IsLoaded)) return;
        // The library's game repeater may prepare elements before Page.Loaded/Frame.Navigated.
        var slot = new RootState(page, root, expected);
        page.Roots.Add(root, slot);
        try
        {
            root.Loaded += slot.Loaded;
            root.DataContextChanged += slot.ContextChanged;
            Probe(slot);
        }
        catch
        {
            Release(slot);
            throw;
        }
    }

    private void Probe(RootState slot)
    {
        if (!slot.IsCurrent) return;
        // ElementPrepared may precede the final binding for a recycled library button.
        if (slot.Page.Repeater is not null && slot.Page.CurrentItem(slot.Root) is { } current)
            NoteContainerBinding(slot, current);
        // 主 GridView 不遍历选框等宿主控件，只在宿主自己的卡片模板中找卡片。
        var card = slot.Root switch
        {
            GridViewItem item => (item.ContentTemplateRoot as FrameworkElement)?.FindName("GalgamePrefabRoot") as FrameworkElement,
            Button { Content: FrameworkElement content } when content.GetType() == _cardType => content,
            _ => FindVisual(slot.Root, element => element.GetType() == _cardType) as FrameworkElement
        };
        // 模板转场中暂不可见时，等新卡片确立；不要因一次空查找拆掉旧装饰。
        if (card is not null && card.GetType() == _cardType)
        {
            if (!ReferenceEquals(card, slot.Card))
            {
                ReleaseCard(slot);
                if (slot.Page.Cards.TryGetValue(card, out var prior)) Release(prior);
                slot.Card = card;
                slot.Page.Cards.Add(card, slot);
                card.Loaded += slot.Loaded;
                card.Unloaded += slot.CardUnloaded;
                card.DataContextChanged += slot.ContextChanged;
            }
            if (slot.Token is null && (!slot.CardWasUnloaded || card.IsLoaded))
            {
                slot.Token = card.RegisterPropertyChangedCallback(_cardGalgameProperty!, slot.GalgameChanged);
                slot.CardWasUnloaded = false;
            }
            Refresh(slot);
        }
        // 部分虚拟化事件先于容器索引或模板绑定更新，下一次布局重新核对，不沿用旧颜色。
        if (slot.Game is null && slot.Root.IsLoaded && !slot.WaitedForLayout)
        {
            slot.WaitedForLayout = true;
            slot.Root.LayoutUpdated += slot.LayoutReady;
        }
    }

    private void Refresh(RootState slot, bool fromModelProperty = false)
    {
        if (!slot.IsCurrent || slot.Card is not FrameworkElement card ||
            card.GetValue(_cardGalgameProperty!) is not Galgame game || game.Uuid == Guid.Empty) return;
        if (!fromModelProperty && slot.BoundUuid == Guid.Empty && slot.Expected.Uuid != game.Uuid) return;
        // GalgameProperty drives the actual cover and title. A lagging container/index must not veto it.
        if (slot.PendingUuid is Guid pending)
        {
            if (pending != game.Uuid && (slot.BoundUuid == Guid.Empty || slot.BoundUuid == game.Uuid)) return;
            slot.PendingUuid = null;
        }
        var identityChanged = slot.BoundUuid != game.Uuid;
        if (identityChanged) slot.Decoration?.InvalidateBinding();
        slot.BoundUuid = game.Uuid;
        if (!ReferenceEquals(slot.Game, game))
        {
            if (slot.Watch is { } previous)
            {
                _modelWatches.Remove(previous);
                Safely("解绑旧游戏状态", previous.Dispose);
            }
            slot.Game = game;
            slot.Watch = new PlayTypeWatch(game, slot);
            _modelWatches.Add(slot.Watch);
            if (--_watchSweepCountdown == 0)
            {
                SweepModelWatches();
                _watchSweepCountdown = 128;
            }
        }
        var cover = _coverField!.GetValue(card) as Grid;
        var style = ResolveStyle(game, out var favorite, out var favoriteStyle);
        var showStar = favorite && _data.ShowFavoriteStar;
        if (cover is null || !_data.Enabled || (style is null && !showStar))
        {
            HideDecoration(slot);
            return;
        }
        if (!_decorations.TryGetValue(card, out var decoration) || !decoration.Matches(slot.Page, slot.Root, cover))
        {
            if (decoration is not null)
            {
                _decorations.Remove(card);
                decoration.Dispose();
            }
            // Library realizes Button/GalgamePrefab before the card is loaded. Keep model
            // tracking above, but leave first decoration to the root/card Loaded callbacks.
            if (cover.Children.Count == 0 ||
                (slot.Page.Repeater is not null && (!slot.Root.IsLoaded || !card.IsLoaded))) return;
            decoration = new Decoration(slot.Page, slot.Root, card, cover);
            _decorations.Add(card, decoration);
        }
        slot.Decoration = decoration;
        var thickness = favoriteStyle ? _data.FavoriteBorderThickness : _data.BorderThickness;
        decoration.Update(style, _data.EnableGradient, style is null ? 0 : thickness,
            style is null ? 0 : _data.OuterGlowIntensity, _data.OuterGlowBlurRadius, showStar, favoriteStyle,
            _data.EnableHoverEffects);
    }

    private HighlightStyleConfig? ResolveStyle(Galgame game, out bool favorite, out bool favoriteStyle)
    {
        favorite = _data.FavoriteGameUuids.Contains(game.Uuid);
        favoriteStyle = favorite && _data.Favorite.Enabled;
        if (favoriteStyle) return _data.Favorite;
        var statusStyle = game.PlayType switch
        {
            PlayType.Playing => _data.Playing,
            PlayType.Played => _data.Played,
            PlayType.WantToPlay => _data.WantToPlay,
            PlayType.Shelved => _data.Shelved,
            PlayType.Abandoned => _data.Abandoned,
            _ => null
        };
        return statusStyle is { Enabled: true } ? statusStyle : null;
    }

    private void StartCardHover(Decoration decoration)
    {
        if (_uninstalling || _unpatch is null || !_data.Enabled || !_data.EnableHoverEffects) return;
        if (ReferenceEquals(_hoveredDecoration, decoration)) return;
        StopCardHover();
        _hoveredDecoration = decoration;
        try { if (!decoration.StartHover()) _hoveredDecoration = null; }
        catch
        {
            StopCardHover(decoration);
            throw;
        }
    }

    private void StopCardHover(Decoration? only = null)
    {
        var previous = _hoveredDecoration;
        if (previous is null || (only is not null && !ReferenceEquals(previous, only))) return;
        _hoveredDecoration = null;
        Safely("停止悬停光效", previous.StopHover);
    }

    private void ClearGame(RootState slot)
    {
        HideDecoration(slot);
        if (slot.Watch is { } watch)
        {
            _modelWatches.Remove(watch);
            Safely("解绑游戏状态", watch.Dispose);
        }
        slot.Watch = null;
        slot.Game = null;
        slot.BoundUuid = Guid.Empty;
        slot.PendingUuid = null;
    }

    private void HideDecoration(RootState slot)
    {
        if (slot.Decoration is { } decoration) Safely("隐藏高光层", decoration.Hide);
        slot.Decoration = null;
    }

    private void MarkPendingBinding(RootState slot, Galgame? game)
    {
        if (game is null || game.Uuid == Guid.Empty) return;
        // A container callback may lag behind the live item or the authoritative DP.
        if (slot.Page.CurrentItem(slot.Root)?.Uuid != game.Uuid) return;
        if (game.Uuid == slot.BoundUuid)
        {
            slot.PendingUuid = null;
            return;
        }
        var liveUuid = (slot.Card?.GetValue(_cardGalgameProperty!) as Galgame)?.Uuid;
        if (liveUuid is { } uuid && uuid != Guid.Empty && uuid != slot.BoundUuid) return;
        slot.PendingUuid = game.Uuid;
        slot.Decoration?.InvalidateBinding();
    }

    private void NoteContainerBinding(RootState slot, Galgame? expected)
    {
        if (expected is null || expected.Uuid == Guid.Empty) return;
        if (slot.Expected.Uuid != expected.Uuid) MarkPendingBinding(slot, expected);
        slot.Expected = expected;
    }

    private void OnBindingChanged(RootState slot, FrameworkElement sender, object? newContext)
    {
        if (!slot.IsCurrent || (!ReferenceEquals(sender, slot.Card) && !ReferenceEquals(sender, slot.Root))) return;
        MarkPendingBinding(slot, newContext as Galgame);
        Probe(slot);
    }

    private void OnCardModelChanged(RootState slot, DependencyObject sender)
    {
        if (!slot.IsCurrent || !ReferenceEquals(sender, slot.Card) ||
            sender.GetValue(_cardGalgameProperty!) is not Galgame { Uuid: var uuid } || uuid == Guid.Empty) return;
        // A real, nonempty DP change wins over container event order. Stay on this UI callback.
        slot.PendingUuid = null;
        Refresh(slot, fromModelProperty: true);
    }

    private void UnregisterCardModel(RootState slot, FrameworkElement card)
    {
        if (slot.Token is not { } token) return;
        slot.Token = null;
        Safely("解绑卡片模型属性", () => card.UnregisterPropertyChangedCallback(_cardGalgameProperty!, token));
    }

    private void ReleaseCard(RootState slot)
    {
        ClearGame(slot);
        if (slot.Card is not { } card) return;
        slot.Page.Cards.Remove(card);
        UnregisterCardModel(slot, card);
        Safely("解绑卡片加载", () => card.Loaded -= slot.Loaded);
        Safely("解绑卡片卸载", () => card.Unloaded -= slot.CardUnloaded);
        Safely("解绑卡片数据上下文", () => card.DataContextChanged -= slot.ContextChanged);
        slot.Card = null;
        slot.CardWasUnloaded = false;
    }

    private void Release(RootState slot)
    {
        slot.Page.Roots.Remove(slot.Root);
        Safely("解绑容器加载", () => slot.Root.Loaded -= slot.Loaded);
        Safely("解绑容器换绑", () => slot.Root.DataContextChanged -= slot.ContextChanged);
        if (slot.WaitedForLayout) Safely("解绑延迟布局检查", () => slot.Root.LayoutUpdated -= slot.LayoutReady);
        ReleaseCard(slot);
    }

    private void DetachPage(PageState page)
    {
        _pages.Remove(page.Page);
        DetachFavoriteOverflow(page);
        if (page.FavoriteFlyout is { } flyout) DetachFavoriteMenu(flyout);
        Safely("解绑页面加载", () => page.Page.Loaded -= page.Loaded);
        if (page.Grid is { } grid) Safely("解绑 GridView", () => grid.ContainerContentChanging -= page.ContainerChanging);
        if (page.Repeater is { } repeater)
        {
            Safely("解绑 ItemsRepeater 实现", () => repeater.ElementPrepared -= page.ElementPrepared);
            Safely("解绑 ItemsRepeater 回收", () => repeater.ElementClearing -= page.ElementClearing);
        }
        foreach (var root in page.Roots.Values.ToArray()) Release(root);
    }

    private void RefreshTrackedCards(Guid? uuid = null) => DispatchUi(() =>
    {
        SweepModelWatches();
        foreach (var (_, page) in _pages.ToArray())
            if (page.IsActive)
                foreach (var slot in page.Roots.Values.ToArray())
                    if (uuid is null || slot.BoundUuid == uuid || slot.Uuid == uuid) Safely("刷新卡片", () => Probe(slot));
    });

    private void RefreshTrackedFavoriteBadges() => DispatchUi(() =>
    {
        var enabled = _data.Enabled && _data.ShowFavoriteStar;
        foreach (var (_, page) in _pages.ToArray())
            foreach (var slot in page.Roots.Values.ToArray())
            {
                if (!slot.IsCurrent) continue;
                var show = enabled && _data.FavoriteGameUuids.Contains(slot.BoundUuid);
                Safely("更新收藏星标", () =>
                {
                    if (slot.Decoration is { } decoration && slot.Card is { } card)
                    {
                        var game = card.GetValue(_cardGalgameProperty!) as Galgame;
                        if (game is { Uuid: var uuid } && uuid != Guid.Empty && uuid != slot.BoundUuid)
                            Refresh(slot);
                        else decoration.UpdateFavoriteBadge(show && slot.PendingUuid is null);
                    }
                    else if (show && page.IsActive) Probe(slot);
                });
            }
    });

    private void SweepModelWatches()
    {
        foreach (var watch in _modelWatches.ToArray())
            if (!watch.IsAlive)
            {
                watch.Dispose();
                _modelWatches.Remove(watch);
            }
    }

    private void StopHighlightHooksOnUi()
    {
        StopCardHover();
        StopFavoriteFeatures();
        if (_navigationFrame is { } frame)
        {
            Safely("解绑导航前事件", () => frame.Navigating -= OnNavigating);
            Safely("解绑导航完成事件", () => frame.Navigated -= OnNavigated);
        }
        _navigationFrame = null;
        foreach (var (_, page) in _pages.ToArray()) Safely("清理页面", () => DetachPage(page));
        foreach (var (card, decoration) in _decorations.ToArray())
        {
            _decorations.Remove(card);
            Safely("释放封面装饰", decoration.Dispose);
        }
        foreach (var watch in _modelWatches) Safely("解绑剩余游戏状态", watch.Dispose);
        _modelWatches.Clear();
        _watchSweepCountdown = 128;
        if (_unpatch is { } unpatch) Safely("撤销 Harmony 补丁", unpatch);
        _unpatch = null;
        if (ReferenceEquals(_owner, this)) _owner = null;
    }

    private Task StopHighlightHooksAsync()
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            _hostApi.InvokeOnMainThread(() =>
            {
                try
                {
                    if (_hostPluginEntry is { } entry) Safely("解绑宿主插件状态", () => entry.PropertyChanged -= HostPluginChanged);
                    _hostPluginEntry = null;
                    _hostPluginEnabled = null;
                    StopHighlightHooksOnUi();
                }
                catch (Exception exception) { LogHighlight("清理高光失败", exception); }
                finally { done.TrySetResult(); }
            });
        }
        catch (Exception exception) { LogHighlight("调度卸载失败", exception); done.TrySetResult(); }
        return done.Task;
    }

    private void DispatchUi(Action action)
    {
        if (!_uninstalling)
            Safely("调度 UI", () => _hostApi.InvokeOnMainThread(() =>
            {
                if (!_uninstalling) Safely("处理 UI 回调", action);
            }));
    }

    private void Safely(string operation, Action action)
    {
        try { action(); }
        catch (Exception exception) { LogHighlight(operation, exception); }
    }

    private void LogHighlight(string operation, Exception exception)
    {
        try { _hostApi?.Log(InfoBarSeverity.Warning, $"封面高光：{operation} — {exception.GetType().Name}: {exception.Message}"); }
        catch { /* 日志本身失败时也不能向宿主抛出。 */ }
    }

    private sealed class PageState(Plugin plugin, Page page, GridView? grid, ItemsRepeater? repeater, MenuFlyout? flyout)
    {
        public Plugin Owner { get; } = plugin;
        public Page Page { get; } = page;
        public GridView? Grid { get; } = grid;
        public ItemsRepeater? Repeater { get; } = repeater;
        public MenuFlyout? FavoriteFlyout { get; } = flyout;
        public FavoriteOverflow? Overflow { get; set; }
        public Dictionary<FrameworkElement, RootState> Roots { get; } = new();
        public Dictionary<FrameworkElement, RootState> Cards { get; } = new();
        public bool IsCurrent => Owner._pages.TryGetValue(Page, out var state) && ReferenceEquals(state, this);
        public bool IsLeaving { get; set; }
        public bool IsActive => !IsLeaving && Page.IsLoaded &&
            (Owner._navigationFrame is null || ReferenceEquals(Owner._navigationFrame.Content, Page));

        public Galgame? CurrentItem(FrameworkElement root)
        {
            if (Grid is not null) return Grid.ItemFromContainer(root) as Galgame;
            if (Repeater is null) return null;
            return ItemAt(Repeater.GetElementIndex(root));
        }

        private Galgame? ItemAt(int index) => Repeater?.ItemsSourceView is { } items && index >= 0 && index < items.Count
            ? items.GetAt(index) as Galgame : null;

        public void Scan()
        {
            if (!IsCurrent || !IsActive) return;
            if (Grid?.ItemsPanelRoot is Panel panel)
                foreach (var item in panel.Children.OfType<GridViewItem>()) Owner.BindRoot(this, item, CurrentItem(item));
            if (Repeater is { } list)
                for (var i = 0; i < VisualTreeHelper.GetChildrenCount(list); i++)
                    if (VisualTreeHelper.GetChild(list, i) is FrameworkElement root)
                        Owner.BindRoot(this, root, CurrentItem(root));
        }

        public void Loaded(object sender, RoutedEventArgs args) => Owner.DispatchUi(() =>
        {
            if (!IsCurrent) return;
            Owner.DiscoverCurrentPage();
            Owner.Safely("追加游戏页收藏筛选", () => Owner.AttachFavoriteOverflow(this));
            Scan();
        });
        public void ContainerChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
        {
            // 事件参数会复用；在宿主回调返回前复制必要数据。
            Owner.Safely("读取 GridView 容器事件", () =>
            {
                if (!ReferenceEquals(sender, Grid) || args.ItemContainer is not GridViewItem root) return;
                var recycled = args.InRecycleQueue;
                var expected = recycled ? null : args.Item as Galgame;
                Owner.DispatchUi(() => Owner.BindRoot(this, root, expected, recycled));
            });
        }
        public void ElementPrepared(ItemsRepeater sender, ItemsRepeaterElementPreparedEventArgs args) =>
            Owner.Safely("读取 ItemsRepeater 实现事件", () =>
            {
                if (!ReferenceEquals(sender, Repeater) || args.Element is not FrameworkElement root) return;
                var expected = ItemAt(args.Index);
                Owner.DispatchUi(() => Owner.BindRoot(this, root, expected));
            });
        public void ElementClearing(ItemsRepeater sender, ItemsRepeaterElementClearingEventArgs args) =>
            Owner.Safely("读取 ItemsRepeater 回收事件", () =>
            {
                if (ReferenceEquals(sender, Repeater) && args.Element is FrameworkElement root)
                    Owner.DispatchUi(() => Owner.BindRoot(this, root, null, recycled: true));
            });
    }

    private sealed class RootState(PageState page, FrameworkElement root, Galgame expected)
    {
        public PageState Page { get; } = page;
        public FrameworkElement Root { get; } = root;
        public Galgame Expected { get; set; } = expected;
        public Guid Uuid => Expected.Uuid;
        public Guid BoundUuid;
        public Guid? PendingUuid;
        public FrameworkElement? Card;
        public bool CardWasUnloaded;
        public Galgame? Game;
        public PlayTypeWatch? Watch;
        public Decoration? Decoration;
        public long? Token;
        public bool WaitedForLayout;
        public bool IsCurrent => Page.IsCurrent && Page.Roots.TryGetValue(Root, out var slot) && ReferenceEquals(slot, this);
        public void Loaded(object sender, RoutedEventArgs args) => Page.Owner.DispatchUi(() => Page.Owner.Probe(this));
        public void LayoutReady(object? sender, object args) => Page.Owner.DispatchUi(() =>
        {
            Root.LayoutUpdated -= LayoutReady;
            Page.Owner.Probe(this);
        });
        public void ContextChanged(FrameworkElement sender, DataContextChangedEventArgs args) =>
            Page.Owner.Safely("跟随容器数据上下文", () => Page.Owner.OnBindingChanged(this, sender, args.NewValue));
        public void GalgameChanged(DependencyObject sender, DependencyProperty property) =>
            Page.Owner.Safely("跟随封面游戏属性", () => Page.Owner.OnCardModelChanged(this, sender));
        public void CardUnloaded(object sender, RoutedEventArgs args)
        {
            if (!IsCurrent || sender is not FrameworkElement card || !ReferenceEquals(Card, card)) return;
            CardWasUnloaded = true;
            Page.Owner.UnregisterCardModel(this, card);
        }
    }

    // 宿主游戏长期存活。订阅不能把未缓存的旧页面强行留在内存中。
    private sealed class PlayTypeWatch : IDisposable
    {
        private readonly Galgame _game;
        private readonly WeakReference<RootState> _slot;
        public bool IsAlive => _slot.TryGetTarget(out _);

        public PlayTypeWatch(Galgame game, RootState slot)
        {
            _game = game;
            _slot = new(slot);
            game.PropertyChanged += Changed;
        }

        public void Dispose() => _game.PropertyChanged -= Changed;

        private void Changed(object? sender, PropertyChangedEventArgs args)
        {
            if (!_slot.TryGetTarget(out var slot)) { Dispose(); return; }
            if (args.PropertyName == nameof(Galgame.PlayType) && ReferenceEquals(slot.Game, sender))
                slot.Page.Owner.DispatchUi(() => slot.Page.Owner.Refresh(slot));
        }
    }
}
