using TrennFix.Core.Categorization;
using TrennFix.Core.Scanning;

namespace TrennFix.App.Services;

public static class AiSetup
{
    /// <summary>A key in the settings, or the SDK's own lookup (ANTHROPIC_API_KEY variable).</summary>
    public static bool IsConfigured(AppSettings s) =>
        !string.IsNullOrEmpty(SecretProtector.Unprotect(s.ProtectedAiApiKey))
        || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY"));

    public static ICategorizer Create(AppSettings s) => new AiCategorizer(SecretProtector.Unprotect(s.ProtectedAiApiKey));
}
