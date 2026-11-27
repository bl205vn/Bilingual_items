namespace BilingualItems.Core.Sources;

/// <summary>
/// Guards file system resolution against directory traversal (".."), rooted escapes,
/// and symlinks/junctions pointing outside an allowed content root (LOCK-05).
/// </summary>
public static class PathContainmentGuard
{
    public static bool TryResolveWithinRoot(string rootDirectory, string relativePath, out string fullPath)
    {
        fullPath = string.Empty;
        if (string.IsNullOrWhiteSpace(rootDirectory) || string.IsNullOrWhiteSpace(relativePath))
            return false;

        string cleanedRelative = relativePath.Trim();
        if (Path.IsPathRooted(cleanedRelative) || cleanedRelative.Contains(':'))
            return false;

        string[] segments = cleanedRelative.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (string seg in segments)
        {
            if (seg == "..")
                return false;
        }

        try
        {
            string normalizedRoot = Path.GetFullPath(rootDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string realRoot = ResolveRealRoot(normalizedRoot);
            string rootWithSep = realRoot + Path.DirectorySeparatorChar;
            string candidate = Path.GetFullPath(Path.Combine(normalizedRoot, cleanedRelative));

            bool inside = candidate.StartsWith(normalizedRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                || candidate.Equals(normalizedRoot, StringComparison.OrdinalIgnoreCase);

            if (!inside)
                return false;

            // Check every existing path component against symlink/junction escapes outside realRoot
            if (HasEscapingReparsePoint(normalizedRoot, segments, rootWithSep, realRoot))
                return false;

            fullPath = candidate;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryResolveExplicitOrWithinRoot(string? rootDirectory, string filePath, out string fullPath)
    {
        fullPath = string.Empty;
        if (string.IsNullOrWhiteSpace(filePath))
            return false;

        if (!string.IsNullOrWhiteSpace(rootDirectory) && !Path.IsPathRooted(filePath))
            return TryResolveWithinRoot(rootDirectory, filePath, out fullPath);

        if (Path.IsPathRooted(filePath))
        {
            foreach (string seg in filePath.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (seg == "..")
                    return false;
            }
            try
            {
                fullPath = Path.GetFullPath(filePath);
                return true;
            }
            catch
            {
                return false;
            }
        }

        return false;
    }

    private static string ResolveRealRoot(string normalizedRoot)
    {
        if (!Directory.Exists(normalizedRoot))
            return normalizedRoot;

        FileSystemInfo? target = new DirectoryInfo(normalizedRoot).ResolveLinkTarget(returnFinalTarget: true);
        return target != null
            ? Path.GetFullPath(target.FullName).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            : normalizedRoot;
    }

    private static bool HasEscapingReparsePoint(string normalizedRoot, string[] segments, string rootWithSep, string realRoot)
    {
        string cursor = normalizedRoot;
        foreach (string seg in segments)
        {
            cursor = Path.Combine(cursor, seg);
            FileSystemInfo? info = Directory.Exists(cursor)
                ? new DirectoryInfo(cursor)
                : (File.Exists(cursor) ? new FileInfo(cursor) : null);

            if (info == null)
                break;

            FileSystemInfo? resolved = info.ResolveLinkTarget(returnFinalTarget: true);
            if (resolved != null)
            {
                string realTarget = Path.GetFullPath(resolved.FullName).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                bool insideRealRoot = realTarget.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase)
                    || realTarget.Equals(realRoot, StringComparison.OrdinalIgnoreCase);
                if (!insideRealRoot)
                    return true;
            }
        }
        return false;
    }
}
