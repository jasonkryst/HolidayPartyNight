namespace NorthPole.Api.Logging;

/// <summary>
/// Makes text from outside (request paths, route values, phone reports) safe to put in a log line:
/// no line breaks or control characters, so nobody can forge an extra entry, and a length cap.
/// </summary>
public static class LogSafe
{
    public static string Text(string? value, int max = 200)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var flat = value.Replace("\r\n", " ⏎ ").Replace("\n", " ⏎ ").Replace("\r", " ⏎ ");
        var clean = new string(flat.Where(c => !char.IsControl(c)).ToArray()).Trim();
        return clean.Length <= max ? clean : clean[..max] + "…";
    }
}
