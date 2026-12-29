using System.Globalization;
using LantanaGroup.Link.Nhsn.App.Bff.Settings;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Session;

public static class LocaleFallback
{
    public static bool IsValidLocale(string? locale)
    {
        if (string.IsNullOrWhiteSpace(locale))
        {
            return false;
        }

        if (locale.Contains("..", StringComparison.Ordinal) || locale.Contains('/') || locale.Contains('\\'))
        {
            return false;
        }

        try
        {
            _ = CultureInfo.GetCultureInfo(locale);
            return true;
        }
        catch (CultureNotFoundException)
        {
            return false;
        }
    }

    public static IReadOnlyList<string> BuildChain(string? locale)
    {
        var locales = new List<string>();
        if (!string.IsNullOrWhiteSpace(locale))
        {
            locales.Add(locale);

            var separatorIndex = locale.IndexOf('-');
            if (separatorIndex > 0)
            {
                locales.Add(locale[..separatorIndex]);
            }
        }

        if (!locales.Contains(NhsnAppConstants.DefaultLocale, StringComparer.OrdinalIgnoreCase))
        {
            locales.Add(NhsnAppConstants.DefaultLocale);
        }

        return locales.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static string ResolveResourceDirectory(string? configuredPath, string contentRootPath)
    {
        if (string.IsNullOrWhiteSpace(configuredPath))
        {
            configuredPath = NhsnAppConstants.DefaultLocalizationDirectory;
        }

        return Path.IsPathRooted(configuredPath)
            ? Path.GetFullPath(configuredPath)
            : Path.GetFullPath(Path.Combine(contentRootPath, configuredPath));
    }

    public static string? CombineUnderRoot(string root, params string[] parts)
    {
        var rootPath = Path.GetFullPath(root);
        var filePath = Path.GetFullPath(Path.Combine([rootPath, .. parts]));
        var rootWithSeparator = Path.EndsInDirectorySeparator(rootPath) ? rootPath : rootPath + Path.DirectorySeparatorChar;

        return filePath.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase) ? filePath : null;
    }
}
