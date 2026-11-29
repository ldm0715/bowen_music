using Bowen.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Bowen.WinUI.Controls;

/// <summary>音质档位的细框小徽标：标准灰 / HQ 蓝 / SQ 金。</summary>
/// <remarks>
/// 播放条与歌词页的音质按钮、音质弹层里的每一行都用它，三处观感一致。
/// 配色见 <c>Themes/Quality.xaml</c>。
/// </remarks>
public sealed partial class AudioQualityChip : UserControl
{
    public AudioQualityChip()
    {
        InitializeComponent();
        Apply();
    }

    private static void OnDisplayChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
        => ((AudioQualityChip)sender).Bindings.Update();

    public static readonly DependencyProperty QualityProperty = DependencyProperty.Register(
        nameof(Quality), typeof(AudioQuality?), typeof(AudioQualityChip),
        new PropertyMetadata(null, OnChipChanged));

    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(
        nameof(Label), typeof(string), typeof(AudioQualityChip), new PropertyMetadata("", OnDisplayChanged));

    public static readonly DependencyProperty IsCurrentProperty = DependencyProperty.Register(
        nameof(IsCurrent), typeof(bool), typeof(AudioQualityChip), new PropertyMetadata(true, OnChipChanged));

    /// <summary>要显示的档位。为空（还没取到音源）时只出文字不出边框。</summary>
    public AudioQuality? Quality
    {
        get => (AudioQuality?)GetValue(QualityProperty);
        set => SetValue(QualityProperty, value);
    }

    /// <summary>徽标里的文字，通常是档位名。</summary>
    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    /// <summary>是否当前档。非当前档淡一档，一眼看出正在用哪一档。</summary>
    public bool IsCurrent
    {
        get => (bool)GetValue(IsCurrentProperty);
        set => SetValue(IsCurrentProperty, value);
    }

    private static void OnChipChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
        => ((AudioQualityChip)sender).Apply();

    /// <summary>
    /// 档位与当前态一起应用：四组元素选一组显示，非当前档整体收暗。
    /// </summary>
    private void Apply()
    {
        StandardChip.Visibility = Formats.Visible(Quality == AudioQuality.Standard);
        HighChip.Visibility = Formats.Visible(Quality == AudioQuality.High);
        LosslessChip.Visibility = Formats.Visible(Quality == AudioQuality.Lossless);
        UnknownLabel.Visibility = Formats.Visible(Quality is null);
        ChipRoot.Opacity = IsCurrent ? 1 : 0.45;
        Bindings.Update();
    }
}
