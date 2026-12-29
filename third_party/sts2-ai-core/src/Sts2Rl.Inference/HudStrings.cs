using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Sts2Rl.Inference;

public enum AiModMode
{
    Off = 0,
    Advisor = 1,
    AutoCombat = 2,
    AutoFullRun = 3,
}

/// <summary>
/// Typed HUD copy backed by one JSON table per game language (<c>i18n/&lt;code&gt;.json</c>, keys match member names).
/// Missing entries fall back to English, so adding a language only takes a new JSON file.
/// </summary>
public sealed class HudStrings
{
    public const string FallbackLanguage = "eng";

    private readonly Dictionary<string, string> _table;
    private readonly HudStrings? _fallback;

    public HudStrings(string? json, HudStrings? fallback = null)
    {
        _table = Parse(json);
        _fallback = fallback;
    }

    /// <summary>Maps the game's language code (or an OS locale such as <c>zh_TW</c>) to a table file name.</summary>
    public static string NormalizeLanguageCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return FallbackLanguage;
        }

        string norm = code.Trim().ToLowerInvariant().Replace('_', '-');
        if (norm.StartsWith("zh"))
        {
            return norm == "zht" || norm.Contains("hant") || norm.Contains("tw") || norm.Contains("hk") || norm.Contains("mo")
                ? "zht"
                : "zhs";
        }
        return norm == "en" || norm.StartsWith("en-") ? FallbackLanguage
            : norm == "spa" ? "esp" // Latin American and European Spanish share one table.
            : norm;
    }

    public string Title => Text();
    public string KpiWin => Text();
    public string ModeShort(AiModMode mode) => Text($"ModeShort.{mode}");
    public string ModeTooltip(AiModMode mode) => Text($"ModeTooltip.{mode}");

    /// <summary>Words of the overlay itself (<c>Ui.*</c> entries).</summary>
    public string Ui(string key) => Text("Ui." + key);

    // Status & banners.
    public string StatusPaused => Text();
    public string StatusWaiting => Text();
    public string StatusUnsupportedCharacter => Text();
    public string StatusTransition => Text();
    public string StatusTeammateActing => Text();
    public string StatusTeammateThinking(float remainSec) => Format(nameof(StatusTeammateThinking), remainSec);
    public string StatusAutoPaused(int count, string err) => Format(nameof(StatusAutoPaused), count, err);
    public string StatusWaitingTeammate(string allyName, string actionLabel, float remainSec) =>
        Format(nameof(StatusWaitingTeammate), allyName, actionLabel, remainSec);
    public string WarnUnknownCards(string cardNames) => Format(nameof(WarnUnknownCards), cardNames);
    public string WarnNonStandardMode => Text();

    /// <summary>Fixed words of the action list and decision kinds (<c>Label.*</c> entries).</summary>
    public string ActionLabel(string key) => Text("Label." + key);

    private string Text([CallerMemberName] string key = "") =>
        _table.GetValueOrDefault(key) ?? _fallback?.Text(key) ?? key;

    private string Format(string key, params object[] args) => string.Format(Text(key), args);

    private static Dictionary<string, string> Parse(string? json)
    {
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(json ?? "{}") ?? new();
        }
        catch (JsonException)
        {
            return new();
        }
    }
}
