namespace MiniLrcMusicPlayer.Core.Services.Updates;

/// <summary>当前应用的打包方式，决定自动更新时下载与安装哪个产物。</summary>
public enum PackageKind
{
    /// <summary>文件夹便携版：zip 解压后运行，更新时下载 zip 并覆盖安装目录。</summary>
    PortableFolder,

    /// <summary>单文件版：单个 exe，更新时下载单个 exe 并替换自身。</summary>
    SingleFile,
}

/// <summary>GitHub Release 中的一个附件。</summary>
public sealed record ReleaseAssetInfo(string Name, string DownloadUrl, long Size);

/// <summary>GitHub Latest Release 的解析结果。</summary>
public sealed record ReleaseInfo(
    string TagName,
    string Name,
    string HtmlUrl,
    string Body,
    DateTimeOffset? PublishedAt,
    bool IsPrerelease,
    IReadOnlyList<ReleaseAssetInfo> Assets);

/// <summary>一次更新检查的结论：是否有新版本，以及匹配当前打包方式的更新附件。</summary>
public sealed record UpdateCheckResult(
    ReleaseInfo Release,
    PackageKind PackageKind,
    string CurrentVersion,
    bool IsUpdateAvailable,
    ReleaseAssetInfo? Asset)
{
    /// <summary>最新版本号（去掉前缀 v）。</summary>
    public string LatestVersion =>
        Release.TagName.StartsWith('v') || Release.TagName.StartsWith('V')
            ? Release.TagName[1..]
            : Release.TagName;
}

/// <summary>下载进度：已接收字节数与总字节数（总大小未知时为 0）。</summary>
public readonly record struct UpdateDownloadProgress(long BytesReceived, long TotalBytes)
{
    public double? Percent => TotalBytes > 0
        ? Math.Clamp(BytesReceived * 100.0 / TotalBytes, 0, 100)
        : null;
}
