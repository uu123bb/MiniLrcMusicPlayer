using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using MiniLrcMusicPlayer.Core.Services;
using MiniLrcMusicPlayer.Core.Services.Updates;

namespace MiniLrcMusicPlayer.Services;

/// <summary>
/// 自动更新服务：检测 GitHub Latest Release，并按当前打包方式安装更新。
/// <list type="bullet">
/// <item>单文件版：下载单文件 exe，退出后由后台脚本替换当前 exe 并重启；</item>
/// <item>文件夹便携版：下载 zip 解压到暂存目录，退出后由后台脚本覆盖安装目录并重启。</item>
/// </list>
/// 用户数据位于 %LocalAppData%\MiniLrcMusicPlayer，不在安装目录内，更新不会影响曲库与设置。
/// </summary>
public sealed class UpdateService : ObservableObject, IDisposable
{
    public const string RepositoryUrl = "https://github.com/uu123bb/MiniLrcMusicPlayer";
    public const string ReleasesUrl = "https://github.com/uu123bb/MiniLrcMusicPlayer/releases/latest";

    private enum UpdateState
    {
        Idle,
        Checking,
        UpToDate,
        Available,
        Downloading,
        Installing,
        Failed,
    }

    private static readonly string[] BoundPropertyNames =
    [
        nameof(CurrentVersionText),
        nameof(StatusText),
        nameof(DownloadPercent),
        nameof(ProgressVisible),
        nameof(ProgressIndeterminate),
        nameof(IsBusy),
        nameof(CanCheck),
        nameof(HasUpdate),
        nameof(CanInstall),
        nameof(ShowInstallButton),
        nameof(ShowReleaseButton),
        nameof(ReleaseNotes),
        nameof(ReleaseNotesHeader),
        nameof(ShowReleaseNotes),
        nameof(LatestVersionText),
    ];

    private readonly AppPaths _paths;
    private readonly HttpClient _http;
    private readonly GitHubReleaseClient _client;
    private readonly PackageKind _packageKind;
    private readonly string _installDirectory;
    private readonly string _installedExePath;

    private UpdateState _state = UpdateState.Idle;
    private string _statusText = "尚未检查更新";
    private ReleaseInfo? _release;
    private ReleaseAssetInfo? _asset;
    private UpdateCheckResult? _result;
    private string? _expectedSha256;
    private double _downloadPercent;
    private bool _progressIndeterminate;
    private bool _progressVisible;

    /// <summary>检查到新版本时触发，参数为形如 v1.2.0 的版本文本（在 UI 线程触发）。</summary>
    public event Action<string>? UpdateAvailable;

    public UpdateService(AppPaths paths)
    {
        _paths = paths;
        _packageKind = AppInfo.PackageKind;
        _installDirectory = Path.GetFullPath(AppContext.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        _installedExePath = Environment.ProcessPath ?? Path.Combine(_installDirectory, "MiniLrcMusicPlayer.exe");

        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = System.Net.DecompressionMethods.All,
            AllowAutoRedirect = true,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectTimeout = TimeSpan.FromSeconds(15),
        };
        _http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", $"{GitHubReleaseClient.UserAgent}/{AppInfo.Version}");
        _client = new GitHubReleaseClient(_http);

        CleanupStaleUpdateFiles();
        Log.Info($"更新服务已就绪：当前版本 {AppInfo.Version}，打包方式 {AppInfo.PackageKindDisplay}，安装目录 {_installDirectory}");
    }

    // ------------------------------------------------------------------ 绑定属性

    public string CurrentVersionText => $"当前版本 {AppInfo.Version} · {AppInfo.PackageKindDisplay}";

    public string LatestVersionText => _result?.LatestVersion is { Length: > 0 } version ? "v" + version : string.Empty;

    public string StatusText => _statusText;

    public double DownloadPercent => _downloadPercent;

    public bool ProgressVisible => _progressVisible;

    public bool ProgressIndeterminate => _progressIndeterminate;

    public bool IsBusy => _state is UpdateState.Checking or UpdateState.Downloading or UpdateState.Installing;

    public bool CanCheck => !IsBusy;

    public bool HasUpdate => _result?.IsUpdateAvailable == true;

    public bool CanInstall => HasUpdate && _asset != null && !IsBusy;

    public bool ShowInstallButton => HasUpdate && _asset != null;

    public bool ShowReleaseButton => HasUpdate && !string.IsNullOrEmpty(ReleaseUrl);

    public string ReleaseUrl => _release?.HtmlUrl ?? string.Empty;

    public string ReleaseNotes => _release?.Body?.Trim() ?? string.Empty;

    public bool ShowReleaseNotes => HasUpdate && !string.IsNullOrWhiteSpace(ReleaseNotes);

    public string ReleaseNotesHeader => $"更新说明（{LatestVersionText}）";

    // ------------------------------------------------------------------ 检查更新

    /// <summary>启动时的自动检查：失败只写日志，不打扰用户。</summary>
    public async Task AutoCheckAsync()
    {
        if (IsBusy)
        {
            return;
        }

        await CheckCoreAsync(manual: false);
    }

    /// <summary>手动检查更新：失败信息显示在设置页状态行。</summary>
    public async Task CheckAsync()
    {
        if (IsBusy)
        {
            return;
        }

        await CheckCoreAsync(manual: true);
    }

    private async Task CheckCoreAsync(bool manual)
    {
        var previousState = _state;
        var previousStatus = _statusText;

        _state = UpdateState.Checking;
        _progressVisible = true;
        _progressIndeterminate = true;
        _downloadPercent = 0;
        _statusText = "正在检查更新…";
        RaiseAll();

        try
        {
            var release = await _client.GetLatestReleaseAsync();
            if (release == null)
            {
                _release = null;
                _asset = null;
                _result = null;
                _expectedSha256 = null;
                _state = UpdateState.UpToDate;
                _statusText = "仓库尚未发布任何正式版本（Release）";
                Log.Info("检查更新：仓库尚无 Release");
                return;
            }

            var result = UpdateAssetSelector.Evaluate(release, _packageKind, AppInfo.Version);
            _release = release;
            _result = result;
            _asset = result.Asset;
            _expectedSha256 = null;

            if (!result.IsUpdateAvailable)
            {
                _state = UpdateState.UpToDate;
                _statusText = $"当前已是最新版本（v{result.LatestVersion}）";
                Log.Info($"检查更新：已是最新版本 {AppInfo.Version}（最新 {release.TagName}）");
                return;
            }

            _state = UpdateState.Available;
            if (_asset != null)
            {
                try
                {
                    var checksums = await _client.GetChecksumsAsync(release);
                    if (checksums.TryGetValue(_asset.Name, out var hash))
                    {
                        _expectedSha256 = hash;
                    }
                    else
                    {
                        Log.Warn($"SHA256SUMS.txt 中未找到 {_asset.Name}，下载后将跳过哈希校验");
                    }
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    Log.Warn("读取 SHA256SUMS.txt 失败，下载后将跳过哈希校验：" + ex.Message);
                }

                _statusText = $"发现新版本 v{result.LatestVersion}（当前 v{AppInfo.Version}），可下载并安装";
            }
            else
            {
                _statusText = $"发现新版本 v{result.LatestVersion}，但该版本没有适用于当前打包方式（{AppInfo.PackageKindDisplay}）的更新文件，请前往 Release 页面手动下载";
            }

            Log.Info($"检查更新：发现新版本 {release.TagName}，匹配附件 {_asset?.Name ?? "（无）"}");
            UpdateAvailable?.Invoke("v" + result.LatestVersion);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.Error("检查更新失败", ex);
            _state = manual ? UpdateState.Failed : previousState;
            _statusText = manual ? $"检查更新失败：{ex.Message}" : previousStatus;
        }
        finally
        {
            _progressVisible = false;
            _progressIndeterminate = false;
            _downloadPercent = 0;
            RaiseAll();
        }
    }

    // ------------------------------------------------------------------ 下载并安装

    /// <summary>
    /// 下载匹配当前打包方式的更新包、校验 SHA-256、暂存并启动后台替换脚本。
    /// 返回 true 表示脚本已启动，调用方应立即关闭应用（脚本会等待进程退出后替换文件并重新启动）。
    /// </summary>
    public async Task<bool> DownloadAndInstallAsync()
    {
        if (!CanInstall || _asset == null || _release == null)
        {
            return false;
        }

        var asset = _asset;
        var release = _release;

        _state = UpdateState.Downloading;
        _downloadPercent = 0;
        _progressVisible = true;
        _progressIndeterminate = false;
        _statusText = $"正在下载 {asset.Name}…";
        RaiseAll();

        try
        {
            Directory.CreateDirectory(_paths.UpdateDownloadsDirectory);
            var downloadPath = Path.Combine(
                _paths.UpdateDownloadsDirectory,
                SanitizeFileName($"{release.TagName}-{asset.Name}"));

            var progress = new Progress<UpdateDownloadProgress>(OnDownloadProgress);
            await _client.DownloadAssetAsync(asset, downloadPath, progress);

            if (!string.IsNullOrEmpty(_expectedSha256))
            {
                _statusText = "正在校验文件完整性…";
                _progressIndeterminate = true;
                RaiseAll();

                var actual = await UpdateChecksums.ComputeSha256Async(downloadPath);
                if (!string.Equals(actual, _expectedSha256, StringComparison.OrdinalIgnoreCase))
                {
                    TryDeleteFile(downloadPath);
                    throw new UpdateException($"下载的 {asset.Name} 未通过 SHA-256 校验（期望 {_expectedSha256}，实际 {actual}），已中止更新");
                }

                Log.Info($"更新包 SHA-256 校验通过：{asset.Name}");
            }

            EnsureInstallDirectoryWritable();

            _state = UpdateState.Installing;
            _progressVisible = false;
            _progressIndeterminate = false;
            _downloadPercent = 0;
            _statusText = "正在准备更新文件…";
            RaiseAll();

            var stagingDir = Path.Combine(_paths.UpdateStagingDirectory, SanitizeFileName(release.TagName));
            if (Directory.Exists(stagingDir))
            {
                Directory.Delete(stagingDir, recursive: true);
            }

            Directory.CreateDirectory(stagingDir);

            string payloadPath;
            string mode;
            if (_packageKind == PackageKind.SingleFile)
            {
                // 单文件版：替换正在运行的 exe
                var stagedExe = Path.Combine(stagingDir, "MiniLrcMusicPlayer.exe");
                File.Copy(downloadPath, stagedExe, overwrite: true);
                payloadPath = stagedExe;
                mode = "single";
            }
            else
            {
                // 文件夹便携版：解压 zip，退出后覆盖安装目录
                var payloadDir = Path.Combine(stagingDir, "payload");
                try
                {
                    ZipFile.ExtractToDirectory(downloadPath, payloadDir, overwriteFiles: true);
                }
                catch (InvalidDataException ex)
                {
                    throw new UpdateException("更新压缩包损坏或格式不正确", ex);
                }

                var payloadExe = Path.Combine(payloadDir, "MiniLrcMusicPlayer.exe");
                if (!File.Exists(payloadExe))
                {
                    throw new UpdateException("更新压缩包中缺少 MiniLrcMusicPlayer.exe");
                }

                payloadPath = payloadDir;
                mode = "folder";
            }

            var scriptPath = Path.Combine(_paths.UpdatesDirectory, "apply-update.ps1");
            Directory.CreateDirectory(_paths.UpdatesDirectory);
            File.WriteAllText(scriptPath, ApplyScript, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            var helperLogPath = Path.Combine(_paths.UpdatesDirectory, "update.log");

            var startInfo = new ProcessStartInfo
            {
                FileName = ResolvePowerShellPath(),
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                WorkingDirectory = _paths.UpdatesDirectory,
            };
            startInfo.ArgumentList.Add("-NoProfile");
            startInfo.ArgumentList.Add("-NonInteractive");
            startInfo.ArgumentList.Add("-ExecutionPolicy");
            startInfo.ArgumentList.Add("Bypass");
            startInfo.ArgumentList.Add("-WindowStyle");
            startInfo.ArgumentList.Add("Hidden");
            startInfo.ArgumentList.Add("-File");
            startInfo.ArgumentList.Add(scriptPath);
            startInfo.ArgumentList.Add("-WaitPid");
            startInfo.ArgumentList.Add(Environment.ProcessId.ToString());
            startInfo.ArgumentList.Add("-Mode");
            startInfo.ArgumentList.Add(mode);
            startInfo.ArgumentList.Add("-Source");
            startInfo.ArgumentList.Add(payloadPath);
            startInfo.ArgumentList.Add("-Target");
            startInfo.ArgumentList.Add(mode == "single" ? _installedExePath : _installDirectory);
            startInfo.ArgumentList.Add("-Exe");
            startInfo.ArgumentList.Add(_installedExePath);
            startInfo.ArgumentList.Add("-WorkDir");
            startInfo.ArgumentList.Add(stagingDir);
            startInfo.ArgumentList.Add("-Download");
            startInfo.ArgumentList.Add(downloadPath);
            startInfo.ArgumentList.Add("-LogPath");
            startInfo.ArgumentList.Add(helperLogPath);

            if (Process.Start(startInfo) == null)
            {
                throw new UpdateException("无法启动更新脚本");
            }

            _statusText = "更新已就绪，应用即将退出并重新启动…";
            Log.Info($"已启动更新脚本：模式 {mode}，版本 {release.TagName}");
            RaiseAll();
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.Error("下载或安装更新失败", ex);
            _state = UpdateState.Failed;
            _progressVisible = false;
            _progressIndeterminate = false;
            _downloadPercent = 0;
            _statusText = ex is UpdateException ? ex.Message : $"更新失败：{ex.Message}";
            RaiseAll();
            return false;
        }
    }

    private void OnDownloadProgress(UpdateDownloadProgress progress)
    {
        if (_state != UpdateState.Downloading)
        {
            return;
        }

        _progressVisible = true;
        _progressIndeterminate = false;
        var received = FormatBytes(progress.BytesReceived);
        if (progress.Percent is double percent)
        {
            _downloadPercent = percent;
            _statusText = $"正在下载更新… {percent:0}%（{received} / {FormatBytes(progress.TotalBytes)}）";
        }
        else
        {
            _downloadPercent = 0;
            _statusText = $"正在下载更新… {received}";
        }

        RaiseAll();
    }

    /// <summary>在浏览器中打开发布页（查看全部 Release / 手动下载）。</summary>
    public void OpenReleasePage()
    {
        var url = string.IsNullOrEmpty(ReleaseUrl) ? ReleasesUrl : ReleaseUrl;
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Warn("打开 Release 页面失败：" + ex.Message);
        }
    }

    private void EnsureInstallDirectoryWritable()
    {
        var probe = Path.Combine(_installDirectory, $".update-write-test-{Guid.NewGuid():N}");
        try
        {
            File.WriteAllText(probe, string.Empty);
            File.Delete(probe);
        }
        catch (Exception ex)
        {
            throw new UpdateException(
                $"应用所在目录不可写（{_installDirectory}），无法自动更新。请将应用移动到可写目录后重试，或前往 Release 页面手动下载。",
                ex);
        }
    }

    private void CleanupStaleUpdateFiles()
    {
        try
        {
            if (Directory.Exists(_paths.UpdateStagingDirectory))
            {
                foreach (var entry in Directory.EnumerateFileSystemEntries(_paths.UpdateStagingDirectory))
                {
                    try
                    {
                        if (Directory.Exists(entry))
                        {
                            Directory.Delete(entry, recursive: true);
                        }
                        else
                        {
                            File.Delete(entry);
                        }
                    }
                    catch
                    {
                        // 被占用 / 权限不足的残留文件忽略
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn("清理更新暂存目录失败：" + ex.Message);
        }

        try
        {
            if (Directory.Exists(_paths.UpdateDownloadsDirectory))
            {
                foreach (var part in Directory.EnumerateFiles(_paths.UpdateDownloadsDirectory, "*.part"))
                {
                    TryDeleteFile(part);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn("清理未完成的下载文件失败：" + ex.Message);
        }
    }

    private static string ResolvePowerShellPath()
    {
        var systemDirectory = Environment.GetFolderPath(Environment.SpecialFolder.System);
        if (!string.IsNullOrEmpty(systemDirectory))
        {
            var path = Path.Combine(systemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
            if (File.Exists(path))
            {
                return path;
            }
        }

        return "powershell.exe";
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder(name.Length);
        foreach (var ch in name)
        {
            builder.Append(Array.IndexOf(invalid, ch) >= 0 ? '_' : ch);
        }

        return builder.Length == 0 ? "update" : builder.ToString();
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024)
        {
            return $"{bytes} B";
        }

        double value = bytes;
        string[] units = ["KB", "MB", "GB"];
        var unit = -1;
        do
        {
            value /= 1024;
            unit++;
        }
        while (value >= 1024 && unit < units.Length - 1);

        return $"{value:0.0} {units[unit]}";
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // 忽略清理失败
        }
    }

    private void RaiseAll()
    {
        foreach (var name in BoundPropertyNames)
        {
            OnPropertyChanged(new PropertyChangedEventArgs(name));
        }
    }

    public void Dispose() => _http.Dispose();

    /// <summary>
    /// 更新辅助脚本：等待应用退出后，按打包方式替换单文件 exe 或覆盖文件夹版安装目录，再重新启动应用。
    /// 仅使用 ASCII 字符，参数（可能包含中文路径）由进程命令行传入。
    /// </summary>
    private const string ApplyScript = """
param(
    [int]$WaitPid,
    [string]$Mode,
    [string]$Source,
    [string]$Target,
    [string]$Exe,
    [string]$WorkDir,
    [string]$Download,
    [string]$LogPath
)
$ErrorActionPreference = 'Stop'

function Write-UpdateLog([string]$Message) {
    try {
        $line = "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') $Message`r`n"
        [System.IO.File]::AppendAllText($LogPath, $line, [System.Text.Encoding]::UTF8)
    } catch { }
}

Write-UpdateLog "helper started: mode=$Mode pid=$WaitPid target=$Target"

$deadline = (Get-Date).AddSeconds(40)
while ((Get-Date) -lt $deadline) {
    if (-not (Get-Process -Id $WaitPid -ErrorAction SilentlyContinue)) { break }
    Start-Sleep -Milliseconds 200
}
Start-Sleep -Milliseconds 500

$ok = $false
try {
    if ($Mode -eq 'single') {
        for ($i = 0; $i -lt 30; $i++) {
            try {
                Copy-Item -LiteralPath $Source -Destination $Target -Force
                $ok = $true
                break
            } catch {
                if ($i -eq 29) { throw }
                Start-Sleep -Milliseconds 500
            }
        }
        Write-UpdateLog "single-file replaced: $Target"
    } else {
        $srcRoot = (Resolve-Path -LiteralPath $Source).Path
        if (-not (Test-Path -LiteralPath $Target)) {
            New-Item -ItemType Directory -Force -Path $Target | Out-Null
        }
        $files = Get-ChildItem -LiteralPath $srcRoot -Recurse -File -Force
        foreach ($file in $files) {
            $relative = $file.FullName.Substring($srcRoot.Length).TrimStart('\')
            $dest = Join-Path $Target $relative
            $destDir = Split-Path -Parent $dest
            if (-not (Test-Path -LiteralPath $destDir)) {
                New-Item -ItemType Directory -Force -Path $destDir | Out-Null
            }
            Copy-Item -LiteralPath $file.FullName -Destination $dest -Force
        }
        $ok = $true
        Write-UpdateLog "folder updated: $($files.Count) files -> $Target"
    }
} catch {
    Write-UpdateLog ("update failed: " + $_.Exception.Message)
}

try {
    if ($WorkDir -and (Test-Path -LiteralPath $WorkDir)) { Remove-Item -LiteralPath $WorkDir -Recurse -Force }
    if ($Download -and (Test-Path -LiteralPath $Download)) { Remove-Item -LiteralPath $Download -Force }
} catch { }

try {
    Start-Process -FilePath $Exe -WorkingDirectory (Split-Path -Parent $Exe)
    Write-UpdateLog "app restarted: $Exe (success=$ok)"
} catch {
    Write-UpdateLog ("failed to restart app: " + $_.Exception.Message)
}
""";
}
