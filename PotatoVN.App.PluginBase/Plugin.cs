using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using GalgameManager.WinApp.Base.Contracts;
using GalgameManager.WinApp.Base.Contracts.PluginUi;
using GalgameManager.WinApp.Base.Models;
using Microsoft.UI.Xaml.Controls;
using PotatoVN.App.PluginBase.Models;

namespace PotatoVN.App.PluginBase;

public partial class Plugin : IPlugin, IPluginSetting
{
    private readonly SemaphoreSlim _saveGate = new(1, 1);
    private IPotatoVnApi _hostApi = null!;
    private PluginData _data = new();
    private bool _recoveredFromInvalidJson;
    private bool _uninstalling;

    public PluginInfo Info { get; } = new()
    {
        Id = new Guid("736a6a15-d3e3-4706-be18-4e9a9deaa149"),
        Name = "封面高光与特别收藏",
        Description = "用可自定义的高光区分游戏的游玩状态，并为特别收藏保留独立的高光和星标。\n当前 P3 版本仅用于验收设置与数据保存，尚未接入封面、右键菜单和筛选。"
    };

    public async Task InitializeAsync(IPotatoVnApi hostApi)
    {
        _hostApi = hostApi;
        try
        {
            _data = PluginData.FromJson(await hostApi.GetDataAsync(), out _recoveredFromInvalidJson);
        }
        catch (Exception exception)
        {
            _recoveredFromInvalidJson = true;
            hostApi.Log(InfoBarSeverity.Warning, $"读取封面高光设置失败：{exception.Message}");
        }
    }

    private async Task SaveSettingsAsync()
    {
        await _saveGate.WaitAsync();
        try
        {
            if (_uninstalling) return;
            // 从界面线程调用。进入队列后取当前快照，迟到的写入不会保存旧状态。
            await _hostApi.SaveDataAsync(JsonSerializer.Serialize(_data));
            _recoveredFromInvalidJson = false;
        }
        finally
        {
            _saveGate.Release();
        }
    }

    public async Task OnUninstallAsync(bool deleteData, Action<TimeSpan> extendWaitHandler, CancellationToken cts)
    {
        _uninstalling = true;
        // 等正在进行的保存结束。不重写或手工删除宿主管理的插件数据。
        await _saveGate.WaitAsync(cts);
        _saveGate.Release();
        // P4 在此解除本插件的过滤器、侧栏按钮和页面事件订阅。
    }
}
