namespace SupaGPO.Core.Offsets;

/// <summary>One dump in the shared folder; a new dump of the same Roblox build has a new <see cref="WrittenUtc"/>.</summary>
public readonly record struct SharedOffsetsFile(string Path, DateTime WrittenUtc);

/// <summary>
/// Offsets dumped once per Roblox build and shared by every Windows user on this PC:
/// %ProgramData%\SupaOffsets\version-…\offsets.json, written by "Dump Offsets.bat" (RbxDumperV2 folder).
/// Offsets depend only on the Roblox build, so one dump serves every account and all Supa macros.
/// </summary>
public static class SharedOffsets
{
    public const string DirectoryVariable = "SUPA_OFFSETS_DIR";
    public const string DumpTool = "Dump Offsets.bat";
    private const string FileName = "offsets.json";

    public static string Root =>
        Environment.GetEnvironmentVariable(DirectoryVariable) is { Length: > 0 } custom
            ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SupaOffsets");

    /// <summary>The dump for exactly this Roblox build, or null.</summary>
    public static SharedOffsetsFile? Find(string? robloxVersion, string? root = null) =>
        IsVersionName(robloxVersion) ? Describe(Path.Combine(root ?? Root, robloxVersion!, FileName)) : null;

    /// <summary>The most recent dump of any build: a starting point until the running Roblox build is known.</summary>
    public static SharedOffsetsFile? FindNewest(string? root = null)
    {
        try
        {
            var dir = new DirectoryInfo(root ?? Root);
            if (!dir.Exists) return null;
            return dir.EnumerateDirectories("version-*")
                .Select(d => Find(d.Name, dir.FullName))
                .Where(f => f is not null)
                .OrderByDescending(f => f!.Value.WrittenUtc)
                .FirstOrDefault();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static SharedOffsetsFile? Describe(string path)
    {
        try
        {
            var file = new FileInfo(path);
            return file.Exists ? new SharedOffsetsFile(file.FullName, file.LastWriteTimeUtc) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>"version-" plus letters and digits only, so the name cannot point outside the shared folder.</summary>
    private static bool IsVersionName(string? name) =>
        name is not null
        && name.StartsWith("version-", StringComparison.OrdinalIgnoreCase)
        && name.Length > "version-".Length
        && name["version-".Length..].All(char.IsAsciiLetterOrDigit);
}
