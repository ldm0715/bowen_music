using System.Numerics;

namespace Bowen.WinUI.Controls;

/// <summary>按实际运行时间采样光斑轨迹，跳过延迟期间的中间帧。</summary>
internal readonly record struct FlowGradientMotion(
    Vector2 RelativeSize,
    Vector3 Offset0,
    Vector3 Offset1,
    Vector3 Offset2,
    float MaxScale,
    double PeriodSeconds)
{
    public (Vector3 Offset, Vector3 Scale) Sample(double seconds)
    {
        var phase = seconds % PeriodSeconds / PeriodSeconds;
        var offset = phase switch
        {
            < 0.35 => Vector3.Lerp(Offset0, Offset1, Ease(phase / 0.35)),
            < 0.70 => Vector3.Lerp(Offset1, Offset2, Ease((phase - 0.35) / 0.35)),
            _ => Vector3.Lerp(Offset2, Offset0, Ease((phase - 0.70) / 0.30)),
        };

        var scalePeriod = PeriodSeconds * 0.85;
        var scalePhase = seconds % scalePeriod / scalePeriod;
        var scale = 1 + (MaxScale - 1) * Ease(1 - Math.Abs(2 * scalePhase - 1));
        return (offset, new Vector3(scale, scale, 1));
    }

    private static float Ease(double t) => (float)(t * t * (3 - 2 * t));
}
