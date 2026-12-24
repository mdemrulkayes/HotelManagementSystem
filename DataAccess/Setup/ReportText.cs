using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace DataAccess.Setup;

internal static class ReportText
{
    private const int MaxLines = 100;

    /// <summary>Old values were typed by users; a line break must not forge a line of the report.</summary>
    public static string OneLine(string value) =>
        new(value.Select(c => char.IsControl(c) || c is '\u2028' or '\u2029' ? ' ' : c).ToArray());

    /// <summary>A heading and a bullet list, cut after <see cref="MaxLines"/> lines. Nothing when the list is empty.</summary>
    public static void AppendList(StringBuilder text, string heading, IReadOnlyCollection<string> lines)
    {
        if (lines.Count == 0)
            return;

        text.Append(heading).Append(" (").Append(lines.Count).Append("):\n\n");
        foreach (var line in lines.Take(MaxLines))
            text.Append("- ").Append(line).Append('\n');
        if (lines.Count > MaxLines)
            text.Append("- and ").Append(lines.Count - MaxLines).Append(" more\n");
        text.Append('\n');
    }

    /// <summary>A value cut to 80 characters for a report line.</summary>
    public static string Short(string value)
    {
        var one = OneLine(value);
        return one.Length <= 80 ? one : one[..80] + "...";
    }
}
