using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace SaltExtraDebug;

internal static class DebugMenuSearch
{
    // Strip display formatting, not arbitrary <words> in names/field values.
    private static readonly Regex Formatting = new(
        @"</?(?:color|alpha|b|i|u|s|size|font|material|mark|smallcaps|uppercase|lowercase|voffset|space|cspace|mspace|indent|line-indent|margin|align|width|link|sprite|noparse|nobr|style)(?:[=\s][^>]*)?>",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Breaks = new(@"<br\s*/?>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal static string PlainText(string label) =>
        label == null ? "" : label.IndexOf('<') < 0 ? label : Formatting.Replace(Breaks.Replace(label, " "), "");

    // Inputs are cached plain-text labels. Matching indices always refer to the
    // original rows, so filtering cannot accidentally invoke a different action.
    internal static int[] FindMatches(IReadOnlyList<string> labels, string query)
    {
        string[] terms = (query ?? "").Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        var matches = new List<int>();
        for (int i = 0; i < labels.Count; i++)
        {
            bool match = true;
            foreach (string term in terms)
                if ((labels[i] ?? "").IndexOf(term, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    match = false;
                    break;
                }
            if (match) matches.Add(i);
        }
        return matches.ToArray();
    }

    internal static bool AllowCloseKey(bool searchFocused, bool escapeKey) => !searchFocused || escapeKey;
}
