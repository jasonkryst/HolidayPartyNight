using System.Text.RegularExpressions;

namespace NorthPole.Api.Startup;

/// <summary>
/// Who runs this site, for the Privacy Policy and Terms pages. Bound from "Legal"
/// (env: LEGAL_OPERATOR, LEGAL_CONTACT, LEGAL_JURISDICTION in docker-compose). All optional:
/// the pages read sensibly without them, and each deployment shows its own details.
/// </summary>
public sealed partial class LegalOptions
{
    public string? OperatorName { get; set; }
    public string? Contact { get; set; }
    public string? Jurisdiction { get; set; }

    public string? ValidOperatorName => Plain(OperatorName, 100);
    public string? ValidJurisdiction => Plain(Jurisdiction, 100);

    /// <summary>An email address or an https:// link; anything else is ignored (it's rendered as a link).</summary>
    public string? ValidContact => Contact?.Trim() is { Length: > 0 and <= 200 } c && (EmailPattern().IsMatch(c) || HttpsPattern().IsMatch(c)) ? c : null;

    private static string? Plain(string? s, int max) =>
        s?.Trim() is { Length: > 0 } t && t.Length <= max && !t.Any(ch => char.IsControl(ch) || ch is '<' or '>') ? t : null;

    [GeneratedRegex(@"^[^@\s<>""']+@[^@\s<>""']+\.[A-Za-z]{2,}$")]
    private static partial Regex EmailPattern();

    [GeneratedRegex(@"^https://[A-Za-z0-9.-]+(?::\d+)?(?:/[^\s<>""']*)?$")]
    private static partial Regex HttpsPattern();
}
