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
        try { InstallPageHooks(); }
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
        _libraryBindingsField = RequireField(_libraryType, "Bindings");
        _libraryRepeaterField = RequireField(RequireNestedType(_libraryType, "LibraryPage_obj1_Bindings"), "obj22");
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
        frame.Navigated += OnNavigated;
        _navigationFrame = frame;
        if (frame.Content is Page page) AttachPage(page);
    }

    private void OnNavigated(object sender, NavigationEventArgs args) => DispatchUi(() =>
    {
        var current = _navigationFrame?.Content as Page;
        // Navigated 可能早于转场结束；不要拆除上一页（包括 WinUI 缓存页）的视觉层。
        if (current is null) return;
        AttachPage(current);
        if (_pages.TryGetValue(current, out var state) && state.IsActive) state.Scan();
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
        var state = new PageState(this, page, grid, repeater);
        _pages.Add(page, state);
        try
        {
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

    private void BindRoot(PageState page, FrameworkElement root, Galgame? expected)
    {
        if (!page.IsCurrent || (!page.IsActive && expected is not null && !page.Roots.ContainsKey(root))) return;
        if (page.Roots.TryGetValue(root, out var old))
        {
            if (expected is not null && ReferenceEquals(old.Expected, expected) && old.Uuid == expected.Uuid)
            {
                Probe(old);
                return;
            }
            Release(old);
        }
        if (expected is null) return;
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
        if (!slot.IsCurrent || !slot.Page.IsActive) return;
        // 主 GridView 不遍历选框等宿主控件，只在宿主自己的卡片模板中找卡片。
        var card = slot.Root switch
        {
            GridViewItem item => (item.ContentTemplateRoot as FrameworkElement)?.FindName("GalgamePrefabRoot") as FrameworkElement,
            Button { Content: FrameworkElement content } when content.GetType() == _cardType => content,
            _ => FindVisual(slot.Root, element => element.GetType() == _cardType) as FrameworkElement
        };
        if (card?.GetType() != _cardType) card = null;
        if (!ReferenceEquals(card, slot.Card))
        {
            ReleaseCard(slot);
            if (card is not null)
            {
                if (slot.Page.Cards.TryGetValue(card, out var prior)) Release(prior);
                slot.Card = card;
                slot.Page.Cards.Add(card, slot);
                slot.Token = card.RegisterPropertyChangedCallback(_cardGalgameProperty!, slot.GalgameChanged);
                card.Loaded += slot.Loaded;
                card.DataContextChanged += slot.ContextChanged;
            }
        }
        Refresh(slot);
        // 部分虚拟化事件先于容器索引或模板绑定更新，下一次布局重新核对，不沿用旧颜色。
        if (slot.Game is null && slot.Root.IsLoaded && !slot.WaitedForLayout)
        {
            slot.WaitedForLayout = true;
            slot.Root.LayoutUpdated += slot.LayoutReady;
        }
    }

    private void Refresh(RootState slot)
    {
        if (!slot.IsCurrent || !slot.Page.IsActive || slot.Card is not FrameworkElement card ||
            !slot.Root.IsLoaded || !card.IsLoaded) return;
        var game = card.GetValue(_cardGalgameProperty!) as Galgame;
        if (game is null || !ReferenceEquals(game, slot.Expected) || game.Uuid != slot.Uuid ||
            !ReferenceEquals(slot.Page.CurrentItem(slot.Root), game) ||
            (card.DataContext is Galgame context && !ReferenceEquals(context, game)))
        {
            ClearGame(slot);
            return;
        }
        if (!ReferenceEquals(slot.Game, game))
        {
            ClearGame(slot);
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
        var style = ResolveStyle(game, out var favorite);
        var showStar = favorite && _data.ShowFavoriteStar;
        if (cover is null || !_data.Enabled || style is null || (!style.Enabled && !showStar))
        {
            HideDecoration(slot);
            return;
        }
        if (!_decorations.TryGetValue(card, out var decoration) || !decoration.Matches(cover))
        {
            if (decoration is not null)
            {
                _decorations.Remove(card);
                decoration.Dispose();
            }
            if (cover.Children.Count == 0) return;
            decoration = new Decoration(this, cover);
            _decorations.Add(card, decoration);
        }
        slot.Decoration = decoration;
        var thickness = favorite ? _data.FavoriteBorderThickness : _data.BorderThickness;
        decoration.Update(style, _data.EnableGradient, style.Enabled ? thickness : 0,
            style.Enabled ? _data.OuterGlowIntensity : 0, _data.OuterGlowBlurRadius, showStar);
    }

    private HighlightStyleConfig? ResolveStyle(Galgame game, out bool favorite)
    {
        favorite = _data.FavoriteGameUuids.Contains(game.Uuid);
        if (favorite) return _data.Favorite;
        return game.PlayType switch
        {
            PlayType.Playing => _data.Playing,
            PlayType.Played => _data.Played,
            PlayType.WantToPlay => _data.WantToPlay,
            PlayType.Shelved => _data.Shelved,
            PlayType.Abandoned => _data.Abandoned,
            _ => null
        };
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
    }

    private void HideDecoration(RootState slot)
    {
        if (slot.Decoration is { } decoration) Safely("隐藏高光层", decoration.Hide);
        slot.Decoration = null;
    }

    private void OnBindingChanged(RootState slot, FrameworkElement? sender, object? newContext)
    {
        if (!slot.IsCurrent) return;
        // 非活动页忽略一般刷新；确实发生换绑时仍立即隐藏旧外观。
        if ((ReferenceEquals(sender, slot.Card) || ReferenceEquals(sender, slot.Root)) &&
            newContext is Galgame context && (!ReferenceEquals(context, slot.Expected) || context.Uuid != slot.Uuid))
            ClearGame(slot);
        if (sender is null && slot.Card?.GetValue(_cardGalgameProperty!) is not Galgame)
            ClearGame(slot);
        else if (sender is null && slot.Card?.GetValue(_cardGalgameProperty!) is Galgame game &&
                 (!ReferenceEquals(game, slot.Expected) || game.Uuid != slot.Uuid))
            ClearGame(slot);
        Probe(slot);
    }

    private void ReleaseCard(RootState slot)
    {
        ClearGame(slot);
        if (slot.Card is not { } card) return;
        slot.Page.Cards.Remove(card);
        Safely("解绑卡片加载", () => card.Loaded -= slot.Loaded);
        Safely("解绑卡片数据上下文", () => card.DataContextChanged -= slot.ContextChanged);
        if (slot.Token is { } token)
            Safely("解绑卡片模型属性", () => card.UnregisterPropertyChangedCallback(_cardGalgameProperty!, token));
        slot.Card = null;
        slot.Token = null;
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
        Safely("解绑页面加载", () => page.Page.Loaded -= page.Loaded);
        if (page.Grid is { } grid) Safely("解绑 GridView", () => grid.ContainerContentChanging -= page.ContainerChanging);
        if (page.Repeater is { } repeater)
        {
            Safely("解绑 ItemsRepeater 实现", () => repeater.ElementPrepared -= page.ElementPrepared);
            Safely("解绑 ItemsRepeater 回收", () => repeater.ElementClearing -= page.ElementClearing);
        }
        foreach (var root in page.Roots.Values.ToArray()) Release(root);
    }

    private void RefreshTrackedCards() => DispatchUi(() =>
    {
        SweepModelWatches();
        foreach (var (_, page) in _pages.ToArray())
            if (page.IsActive)
                foreach (var slot in page.Roots.Values.ToArray())
                    Safely("刷新卡片", () => Probe(slot));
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
        if (_navigationFrame is { } frame) Safely("解绑导航", () => frame.Navigated -= OnNavigated);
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

    private sealed class PageState(Plugin plugin, Page page, GridView? grid, ItemsRepeater? repeater)
    {
        public Plugin Owner { get; } = plugin;
        public Page Page { get; } = page;
        public GridView? Grid { get; } = grid;
        public ItemsRepeater? Repeater { get; } = repeater;
        public Dictionary<FrameworkElement, RootState> Roots { get; } = new();
        public Dictionary<FrameworkElement, RootState> Cards { get; } = new();
        public bool IsCurrent => Owner._pages.TryGetValue(Page, out var state) && ReferenceEquals(state, this);
        public bool IsActive => Page.IsLoaded && (Owner._navigationFrame is null || ReferenceEquals(Owner._navigationFrame.Content, Page));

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
            Scan();
        });
        public void ContainerChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
        {
            // 事件参数会复用；在宿主回调返回前复制必要数据。
            Owner.Safely("读取 GridView 容器事件", () =>
            {
                if (!ReferenceEquals(sender, Grid) || args.ItemContainer is not GridViewItem root) return;
                var expected = args.InRecycleQueue ? null : args.Item as Galgame;
                Owner.DispatchUi(() => Owner.BindRoot(this, root, expected));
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
                    Owner.DispatchUi(() => Owner.BindRoot(this, root, null));
            });
    }

    private sealed class RootState(PageState page, FrameworkElement root, Galgame expected)
    {
        public PageState Page { get; } = page;
        public FrameworkElement Root { get; } = root;
        public Galgame Expected { get; } = expected;
        public Guid Uuid { get; } = expected.Uuid;
        public FrameworkElement? Card;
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
        public void ContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
        {
            var context = args.NewValue;
            Page.Owner.DispatchUi(() => Page.Owner.OnBindingChanged(this, sender, context));
        }
        public void GalgameChanged(DependencyObject sender, DependencyProperty property) =>
            Page.Owner.DispatchUi(() => Page.Owner.OnBindingChanged(this, null, null));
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
