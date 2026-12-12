using System.ComponentModel;
using Bowen.WinUI.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace Bowen.WinUI.Controls;

/// <summary>
/// 更新对话框的内容体。宿主见 <see cref="UpdateDialog"/>。
/// </summary>
public sealed partial class UpdatePanel : UserControl
{
    public UpdatePanel(UpdateViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);

        ViewModel = viewModel;
        InitializeComponent();

        ViewModel.PropertyChanged += OnViewModelChanged;
        RefreshNotes();
    }

    public UpdateViewModel ViewModel { get; }

    /// <summary>
    /// 摘掉订阅。对话框关掉时必须调，避免单例 ViewModel 持有面板及其可视树。
    /// </summary>
    public void Detach() => ViewModel.PropertyChanged -= OnViewModelChanged;

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(UpdateViewModel.NotesDocument)
            or nameof(UpdateViewModel.PreviousReleases)
            or nameof(UpdateViewModel.OmittedReleaseCount))
        {
            RefreshNotes();
        }
    }

    private void RefreshNotes() =>
        Notes.SetDocument(ViewModel.NotesDocument, ViewModel.PreviousReleases, ViewModel.OmittedReleaseCount);
}
