namespace WsaiCommunity.Shared.Utilities;

/// <summary>
/// Substitutes {today} and {yesterday} date placeholders in agent prompt templates.
/// </summary>
public static class PromptBuilder
{
    public static string Build(string template, DateOnly date) =>
        template.Trim()
            .Replace("{yesterday}", date.AddDays(-1).ToString("d MMM yyyy"))
            .Replace("{today}", date.ToString("d MMM yyyy"));
}
