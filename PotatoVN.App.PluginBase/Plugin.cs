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
    private const string DisplayName = "游玩状态增强显示与特别收藏";
    private readonly SemaphoreSlim _saveGate = new(1, 1);
    private IPotatoVnApi _hostApi = null!;
    private PluginData _data = new();
    private bool _recoveredFromInvalidJson;
    private volatile bool _uninstalling;

    public PluginInfo Info { get; } = new()
    {
        Id = new Guid("736a6a15-d3e3-4706-be18-4e9a9deaa149"),
        Name = DisplayName,
        Description = "为「游戏」和「库」中的封面添加可自定义高光和悬停光效，支持右键特别收藏、星标及原生筛选。"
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
            LogHighlight("读取设置失败", exception);
        }
        DispatchUi(InitializeHighlightHooks);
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
        // 优先清理 UI/Harmony，即使宿主已取消等待也要先提交清理。
        await StopHighlightHooksAsync();
        // 等正在进行的保存结束。不重写或手工删除宿主管理的插件数据。
        await _saveGate.WaitAsync(cts);
        _saveGate.Release();
    }
}
