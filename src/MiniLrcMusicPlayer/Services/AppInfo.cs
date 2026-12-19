using System.IO;
using System.Reflection;
using MiniLrcMusicPlayer.Core.Services.Updates;

namespace MiniLrcMusicPlayer.Services;

/// <summary>应用版本与打包方式信息（自动更新根据打包方式选择不同的下载与安装方式）。</summary>
public static class AppInfo
{
    /// <summary>应用版本：来自程序集信息版本（CI 发布时通过 -p:Version / -p:InformationalVersion 注入）。</summary>
    public static string Version { get; } = ResolveVersion();

    /// <summary>当前运行的打包方式：单文件版或文件夹便携版。</summary>
    public static PackageKind PackageKind { get; } = DetectPackageKind();

    public static string PackageKindDisplay => PackageKind switch
    {
        PackageKind.SingleFile => "单文件版",
        _ => "文件夹版（zip）",
    };

    private static string ResolveVersion()
    {
        var assembly = typeof(AppInfo).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            var metadataIndex = informational.IndexOf('+');
            return metadataIndex >= 0 ? informational[..metadataIndex] : informational;
        }

        return assembly.GetName().Version?.ToString(3) ?? "1.0.0";
    }

    private static PackageKind DetectPackageKind()
    {
        // 单文件发布时所有依赖（含 MiniLrcMusicPlayer.dll）都打包进 exe，输出目录只有 MiniLrcMusicPlayer.exe；
        // 文件夹发布时主程序集以独立的 MiniLrcMusicPlayer.dll 与 exe 同目录存放。
        // 这里不读取 Assembly.Location，避免单文件发布触发 IL3000 分析警告。
        var mainAssemblyPath = Path.Combine(AppContext.BaseDirectory, "MiniLrcMusicPlayer.dll");
        return File.Exists(mainAssemblyPath) ? PackageKind.PortableFolder : PackageKind.SingleFile;
    }
}
