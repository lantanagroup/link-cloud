using System.Globalization;
using System.Text.RegularExpressions;

namespace Link.UI.Services;

/// <summary>
/// Names a clone as "Name (Copy)", "Name (Copy 2)", "Name (Copy 3)" and so on. Cloning a copy reuses
/// the original base name, so cloning "Name (Copy)" yields the next free "Name (Copy N)" instead of
/// "Name (Copy) (Copy)".
/// </summary>
public static class CloneNameRules
{
    private static readonly Regex CopySuffix = new(
        @"\s*\(\s*copy(?:\s+(?<n>\d+))?\s*\)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled,
        TimeSpan.FromSeconds(1));

    private static readonly Regex Whitespace = new(
        @"\s+",
        RegexOptions.CultureInvariant | RegexOptions.Compiled,
        TimeSpan.FromSeconds(1));

    /// <summary>
    /// Returns the name with every trailing "(Copy)" or "(Copy N)" suffix removed. A name that is only a
    /// copy suffix is returned trimmed so the clone still has a non-empty base.
    /// </summary>
    public static string BaseName(string? name)
    {
        var current = (name ?? string.Empty).Trim();
        while (true)
        {
            var match = CopySuffix.Match(current);
            if (!match.Success || match.Index == 0)
                return current;
            current = current[..match.Index].TrimEnd();
        }
    }

    /// <summary>
    /// Returns the first free clone name for the source's base name, starting at "(Copy)" and then
    /// "(Copy 2)", "(Copy 3)" and so on. Names are compared without regard to case, repeated whitespace,
    /// or spacing inside a recognized copy suffix.
    /// </summary>
    public static string NextCloneName(string? sourceName, IEnumerable<string?> existingNames)
    {
        ArgumentNullException.ThrowIfNull(existingNames);

        var baseName = BaseName(sourceName);
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var existing in existingNames)
        {
            if (!string.IsNullOrWhiteSpace(existing))
                taken.Add(Normalize(existing));
        }

        for (var copyNumber = 1; ; copyNumber++)
        {
            var candidate = Format(baseName, copyNumber);
            if (!taken.Contains(Normalize(candidate)))
                return candidate;
        }
    }

    private static string Format(string baseName, int copyNumber)
    {
        var suffix = copyNumber == 1
            ? "(Copy)"
            : string.Create(CultureInfo.InvariantCulture, $"(Copy {copyNumber})");
        return baseName.Length == 0 ? suffix : baseName + " " + suffix;
    }

    /// <summary>
    /// Canonical form used for collision checks: whitespace is collapsed and every trailing copy suffix is
    /// rewritten in its standard form, so "Template(Copy)" and "Template ( Copy )" both compare equal to
    /// "Template (Copy)".
    /// </summary>
    private static string Normalize(string name)
    {
        var current = Whitespace.Replace(name.Trim(), " ");
        var suffixes = new Stack<string>();
        while (true)
        {
            var match = CopySuffix.Match(current);
            if (!match.Success)
                break;

            var number = match.Groups["n"];
            suffixes.Push(number.Success
                ? string.Create(CultureInfo.InvariantCulture, $"(Copy {number.Value})")
                : "(Copy)");

            if (match.Index == 0)
            {
                current = string.Empty;
                break;
            }

            current = current[..match.Index].TrimEnd();
        }

        if (suffixes.Count == 0)
            return current;

        var canonical = string.Join(" ", suffixes);
        return current.Length == 0 ? canonical : current + " " + canonical;
    }
}
