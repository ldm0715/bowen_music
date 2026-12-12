using Bowen.Core.Models;
using Bowen.Core.Services.Abstractions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bowen.WinUI.ViewModels;

/// <summary>
/// 列表页显示偏好的**唯一持有者**：封面卡片 / 行列表，以及右下角快捷操作栏的排列方向。
/// </summary>
/// <remarks>
/// <para>
/// 单例。搜索结果的歌单 / 专辑 / 歌手三个页签与「收藏的专辑」「收藏的歌单」两页都直接绑它的
/// <see cref="UseGrid"/>，而不是各自在 ViewModel 里存一份 —— 存多份就要同步，漏一处就是
/// 「在收藏页切了卡片、回搜索页还是列表」，而搜索页的 ViewModel 恰恰是单例、活得更久。
/// </para>
/// <para>
/// 页面 ViewModel 只把它当属性透出去（XAML 里写 <c>ViewModel.ViewMode.UseGrid</c>）：
/// <c>x:Bind</c> 只要求最后一步可通知，而这一层是单例、实例不换，所以页面侧不需要任何订阅，
/// 也就没有「临时 ViewModel 订阅单例服务」那种泄漏。
/// </para>
/// <para>
/// <see cref="QuickActionsLayout"/> 由 <c>TrackListView</c> 通过 App 资源取这一份实例，
/// 设置页改完所有列表立即换排布，不必重建页面。
/// </para>
/// </remarks>
public sealed partial class ViewModeService : ObservableObject
{
    private readonly IViewModeSettingsStore _store;
    private bool _useGrid;
    private bool _defaultUseGrid;
    private QuickActionsLayout _quickActionsLayout;
    private bool _compactDetailHeader;

    public ViewModeService(IViewModeSettingsStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;

        // 读一次就够：构造之后不再从文件读回来。
        // 读到的是**默认值**，当前状态下一次从它起步，之后两者各走各的。
        var saved = store.Load();
        _defaultUseGrid = saved.UseGrid;
        _useGrid = _defaultUseGrid;
        _quickActionsLayout = saved.QuickActionsLayout;
        _compactDetailHeader = saved.CompactDetailHeader;
    }

    /// <summary>
    /// 当前用不用封面卡片。
    /// </summary>
    /// <remarks>
    /// <b>不落盘。</b> 页面工具栏上切一下只影响当前这一次浏览 —— 它是「这一眼想怎么看」，
    /// 不是「以后都怎么看」。默认值在 <see cref="DefaultUseGrid"/>，只由设置页改写。
    /// </remarks>
    public bool UseGrid
    {
        get => _useGrid;
        set
        {
            if (!SetProperty(ref _useGrid, value))
            {
                return;
            }

            OnPropertyChanged(nameof(IsList));
        }
    }

    /// <summary>
    /// 默认排布方式。<b>只由设置页改写。</b>
    /// </summary>
    /// <remarks>
    /// 写的时候同时落到当前状态上，用户改完不必去各页面再手动切一遍。
    /// </remarks>
    public bool DefaultUseGrid
    {
        get => _defaultUseGrid;
        set
        {
            if (_defaultUseGrid == value)
            {
                return;
            }

            _defaultUseGrid = value;
            OnPropertyChanged();
            SaveSettings();

            UseGrid = value;
        }
    }

    /// <summary>
    /// 曲目列表右下角快捷操作栏的排列方向。<b>只由设置页改写。</b>
    /// </summary>
    /// <remarks>
    /// 没有「默认值 / 当前值」两层：改完立刻落盘，所有活着的列表同时换排布。
    /// </remarks>
    public QuickActionsLayout QuickActionsLayout
    {
        get => _quickActionsLayout;
        set
        {
            if (_quickActionsLayout == value)
            {
                return;
            }

            _quickActionsLayout = value;
            OnPropertyChanged();
            SaveSettings();
        }
    }

    /// <summary>
    /// 歌单与专辑详情页顶部信息栏是否处于紧凑态。
    /// 修改后立即落盘并同步到所有已打开的详情页与设置页。
    /// </summary>
    public bool CompactDetailHeader
    {
        get => _compactDetailHeader;
        set
        {
            if (_compactDetailHeader == value)
            {
                return;
            }

            _compactDetailHeader = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsDetailHeaderExpanded));
            SaveSettings();
        }
    }

    /// <summary>详情页头部是否处于展开态。</summary>
    public bool IsDetailHeaderExpanded => !_compactDetailHeader;

    [RelayCommand]
    private void ToggleDetailHeader() => CompactDetailHeader = !CompactDetailHeader;

    /// <summary>列表态。<see cref="UseGrid"/> 的反面，给 XAML 里叠加「当前是哪一页」用。</summary>
    /// <remarks>
    /// 单独给一个属性，而不是让 XAML 自己写 <c>!UseGrid</c>：<c>x:Bind</c> 的函数绑定不接受取反，
    /// 而 <c>Formats.VisibleBoth</c> 的两个参数都要求是现成的布尔。
    /// </remarks>
    public bool IsList => !_useGrid;

    [RelayCommand]
    private void Toggle() => UseGrid = !UseGrid;

    /// <summary>把这一份偏好整段写回。所有字段共用一份记录，不能只写自己那一个。</summary>
    private void SaveSettings() => _store.Save(new ViewModeSettings
    {
        UseGrid = _defaultUseGrid,
        QuickActionsLayout = _quickActionsLayout,
        CompactDetailHeader = _compactDetailHeader,
    });
}
