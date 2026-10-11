using Microsoft.AspNetCore.DataProtection;

namespace OetLearner.Api.Services.Rulebook;

// Signed thinking blocks are private continuation metadata, never public chat text.
internal static class AnthropicProviderState
{
    public const string Prefix = "anthropic:v1:";
    public static string Protect(IDataProtectionProvider protection, string conversation, string content)
        => Prefix + protection.CreateProtector("Anthropic.Content.v1", conversation).Protect(content);
    public static string Unprotect(IDataProtectionProvider protection, string conversation, string state)
        => protection.CreateProtector("Anthropic.Content.v1", conversation).Unprotect(state[Prefix.Length..]);
}
