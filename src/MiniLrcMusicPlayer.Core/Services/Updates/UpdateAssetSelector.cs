namespace MiniLrcMusicPlayer.Core.Services.Updates;

/// <summary>
/// 根据打包方式从 Release 附件中挑选更新包。命名约定（与 .github/workflows/package.yml 一致）：
/// <list type="bullet">
/// <item>文件夹便携版：<c>MiniLrcMusicPlayer-&lt;tag&gt;-win-x64.zip</c></item>
/// <item>单文件版：<c>MiniLrcMusicPlayer-&lt;tag&gt;-win-x64-single.exe</c></item>
/// </list>
/// </summary>
public static class UpdateAssetSelector
{
    public const string ChecksumAssetName = "SHA256SUMS.txt";
    public const string RuntimeIdentifier = "win-x64";

    public static string BuildExpectedName(string tag, PackageKind kind)
    {
        var normalizedTag = tag.StartsWith('v') || tag.StartsWith('V') ? tag : "v" + tag;
        return kind == PackageKind.SingleFile
            ? $"MiniLrcMusicPlayer-{normalizedTag}-{RuntimeIdentifier}-single.exe"
            : $"MiniLrcMusicPlayer-{normalizedTag}-{RuntimeIdentifier}.zip";
    }

    public static ReleaseAssetInfo? Select(ReleaseInfo release, PackageKind kind)
    {
        var expected = BuildExpectedName(release.TagName, kind);
        var exact = release.Assets.FirstOrDefault(asset =>
            string.Equals(asset.Name, expected, StringComparison.OrdinalIgnoreCase));
        if (exact != null)
        {
            return exact;
        }

        // 兼容命名略有出入的附件：优先带本次标签的，再按名称排序取第一个
        return release.Assets
            .Where(asset => MatchesName(asset.Name, kind))
            .OrderByDescending(asset => asset.Name.Contains(release.TagName, StringComparison.OrdinalIgnoreCase))
            .ThenBy(asset => asset.Name, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
    }

    public static UpdateCheckResult Evaluate(ReleaseInfo release, PackageKind kind, string currentVersion)
    {
        if (!SemanticVersion.TryParse(release.TagName, out var latest) || latest == null)
        {
            throw new FormatException($"无法解析 Release 标签“{release.TagName}”");
        }

        var current = SemanticVersion.ParseOrDefault(currentVersion) ?? new SemanticVersion(0, 0, 0);
        var isNewer = latest.CompareTo(current) > 0;
        return new UpdateCheckResult(
            release,
            kind,
            currentVersion,
            isNewer,
            isNewer ? Select(release, kind) : null);
    }

    private static bool MatchesName(string name, PackageKind kind)
    {
        if (kind == PackageKind.SingleFile)
        {
            return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                   name.Contains(RuntimeIdentifier, StringComparison.OrdinalIgnoreCase) &&
                   (name.Contains("-single", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("win-x64.exe", StringComparison.OrdinalIgnoreCase));
        }

        return name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
               name.Contains(RuntimeIdentifier, StringComparison.OrdinalIgnoreCase);
    }
}
