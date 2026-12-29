namespace Sts2Rl.Inference;

/// <summary>Pause between two automatic moves: slow, medium, fast, as fast as it goes.</summary>
public static class HudPreferences
{
    public static readonly float[] DelayPresets = { 1.50f, 0.70f, 0.30f, 0.10f };
    public const int DefaultDelayPresetIndex = 1;

    public static int NormalizeDelayPresetIndex(int index)
    {
        int count = DelayPresets.Length;
        int normalized = index % count;
        return normalized < 0 ? normalized + count : normalized;
    }

    public static float GetDelaySeconds(int index) => DelayPresets[NormalizeDelayPresetIndex(index)];
}
