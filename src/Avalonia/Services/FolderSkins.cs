namespace ManiaMapAnalyzerOverlay.Avalonia.Services;

internal sealed record FolderSkin(string Name, string DirectoryPath, global::Avalonia.Size? InitialSize = null, bool IsBuiltIn = false)
{
    internal string Id => FolderSkins.Prefix + Name;
}

internal sealed class FolderSkins(string root)
{
    internal const string Prefix = "folder:";
    internal const string PromptFileName = "SKIN_PROMPT_EN.txt";
    internal const string ReadmeFileName = "README.txt";
    private const string PromptStart = "--- Mania Map Analyzer Overlay skin prompt ---";
    private const string PromptEnd = "--- End of skin prompt ---";
    internal string Root { get; } = Path.GetFullPath(root);

    internal FolderSkins() : this(Path.Combine(AppPaths.DataDirectory, "skins")) { }

    internal string PrepareDirectory()
    {
        Directory.CreateDirectory(Root);
        try
        {
            RefreshReadme();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            AppLogger.Error("Updating the skin prompt in " + Path.Combine(Root, ReadmeFileName), exception);
        }
        return Root;
    }

    private void RefreshReadme()
    {
        using var stream = typeof(FolderSkins).Assembly.GetManifestResourceStream(
            RuntimeAssetDeployment.AssetResourcePrefix + "docs/" + PromptFileName)
            ?? throw new FileNotFoundException("The embedded skin prompt is missing.", PromptFileName);
        using var reader = new StreamReader(stream);
        var prompt = reader.ReadToEnd();
        var path = Path.Combine(Root, ReadmeFileName);
        var current = File.Exists(path) ? File.ReadAllText(path) : string.Empty;
        var section = PromptStart + "\n" + prompt.TrimEnd('\r', '\n') + "\n" + PromptEnd;
        var start = current.IndexOf(PromptStart, StringComparison.Ordinal);
        var end = start < 0 ? -1 : current.IndexOf(PromptEnd, start + PromptStart.Length, StringComparison.Ordinal);
        string updated;
        if (end >= 0)
        {
            updated = current[..start] + section + current[(end + PromptEnd.Length)..];
        }
        else
        {
            // Adopt a plain copy of the prompt, or keep an existing README's own instructions.
            var prefix = current.Length == 0 || current == prompt ? string.Empty : current + "\n\n";
            updated = prefix + section + "\n";
        }

        if (current != updated)
        {
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, updated);
                File.Move(temporary, path, overwrite: true);
            }
            finally
            {
                File.Delete(temporary);
            }
        }
    }

    internal IReadOnlyList<FolderSkin> List()
    {
        if (!Directory.Exists(Root))
        {
            return [];
        }

        return Directory.EnumerateDirectories(Root)
            .Select(path => Find(Prefix + Path.GetFileName(path)))
            .OfType<FolderSkin>()
            .OrderBy(skin => skin.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }

    internal FolderSkin? Find(string id)
    {
        if (!id.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return null;
        }

        var name = id[Prefix.Length..];
        if (!IsPathSegment(name) || FindFile(Root, name + "/index.html") is not { } index)
        {
            return null;
        }

        return new(name, Path.GetDirectoryName(index)!);
    }

    internal static string? FindFile(string root, string relative)
    {
        // Walk each existing component. A lexical prefix alone also accepts links out of the skin.
        var path = root;
        foreach (var segment in relative.Split('/'))
        {
            if (!IsPathSegment(segment) || !Directory.Exists(path) ||
                (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            {
                return null;
            }

            path = Path.Combine(path, segment);
        }

        return File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0 ? path : null;
    }

    private static bool IsPathSegment(string value) => value.Length != 0 && value is not ("." or "..") &&
        value.IndexOfAny(['/', '\\', ':']) < 0 && value.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
        (!OperatingSystem.IsWindows() || (!value.EndsWith(' ') && !value.EndsWith('.')));
}
