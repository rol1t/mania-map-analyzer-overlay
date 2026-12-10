namespace ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.LocalClients;

internal static class LocalChartArtwork
{
    internal static FileStream? Open(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is ".osu" or ".sm" or ".ssc")
        {
            var directory = Path.GetDirectoryName(path);
            if (directory is null || !File.Exists(path))
            {
                return null;
            }
            string? name = null;
            foreach (var line in File.ReadLines(path).Take(2000))
            {
                var text = line.TrimStart();
                if (TryReadOsuBackground(text) is { } background)
                {
                    name = background;
                    break;
                }
                if (text.StartsWith("#BACKGROUND:", StringComparison.OrdinalIgnoreCase))
                {
                    name = text[12..].Trim().TrimEnd(';');
                    break;
                }
                if (text == "[HitObjects]" || text.StartsWith("#NOTES:", StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }
            }
            if (string.IsNullOrWhiteSpace(name) || Path.IsPathRooted(name))
            {
                return null;
            }
            path = Path.GetFullPath(name.Replace('\\', '/'), directory);
            var relative = Path.GetRelativePath(directory, path);
            if (relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) || relative == ".." || Path.IsPathRooted(relative))
            {
                return null;
            }
        }
        if (!File.Exists(path))
        {
            return null;
        }
        var file = File.OpenRead(path);
        if (file.Length is > 0 and <= 32 * 1024 * 1024)
        {
            return file;
        }
        file.Dispose();
        return null;
    }

    private static string? TryReadOsuBackground(string line)
    {
        var fields = line.Split(',', 3, StringSplitOptions.TrimEntries);
        if (fields is not [var kind, "0", var tail] ||
            (kind != "0" && !string.Equals(kind, "Background", StringComparison.OrdinalIgnoreCase)) || !tail.StartsWith('"'))
        {
            return null;
        }

        var closingQuote = tail.IndexOf('"', 1);
        return closingQuote > 1 ? tail[1..closingQuote] : null;
    }
}
