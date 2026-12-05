namespace VoxDeck.App.SystemIntegration;

/// <summary>
/// Dual-language strings for native dialogs, error messages, and background service feedback.
/// Follows the user's configured UI language (<c>zh-CN</c> or <c>en-US</c>).
/// </summary>
public static class BackendText
{
    private static volatile bool _isEnglish;

    public static bool IsEnglish => _isEnglish;

    public static void SetLanguage(string? language) =>
        _isEnglish = language?.StartsWith("en", StringComparison.OrdinalIgnoreCase) == true;

    public static string Pick(bool isEnglish, string zh, string en) => isEnglish ? en : zh;

    public static string L(string zh, string en) => Pick(_isEnglish, zh, en);
}
