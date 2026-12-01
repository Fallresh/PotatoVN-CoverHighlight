using System;
using GalgameManager.WinApp.Base.Contracts.NavigationApi;
using GalgameManager.WinApp.Base.Contracts.NavigationApi.NavigateParameters;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace PotatoVN.App.PluginBase.Controls
{
    public sealed partial class ExamplePage : Page
    {
        private readonly Random _random = new Random();
        public ExamplePage() => XamlResourceLocatorFactory.PluginControlInit(ref _contentLoaded, this);

        private void ButtonBase_OnClick(object sender, RoutedEventArgs e)
        {
            var games = Plugin.HostApi.GetAllGames();
            if (games.Count == 0)
            {
                Button.Content = "没有找到游戏，请先添加游戏";
                GalgamePrefab.Visibility = Visibility.Collapsed;
                HintTextBlock.Visibility = Visibility.Collapsed;
                return;
            }
            GalgamePrefab.Visibility = Visibility.Visible;
            GalgamePrefab.Galgame = games[_random.Next(0, games.Count)];
            HintTextBlock.Visibility = Visibility.Visible;
        }

        /// <summary>
        /// 点击封面 → 跳转到该游戏的详情页（不启动游戏）。
        /// </summary>
        private void GalgamePrefab_OnTapped(object sender, TappedRoutedEventArgs e)
        {
            if (GalgamePrefab.Galgame is not { } game)
                return;
            Plugin.HostApi.NavigateTo(PageEnum.GalgamePage, new GalgamePageNavParameter
            {
                Galgame = game,
                StartGame = false,
            });
            e.Handled = true;
        }
    }
}
