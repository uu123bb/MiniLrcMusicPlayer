using System.Globalization;
using System.Numerics;

namespace MiniLrcMusicPlayer.Core.Services.Updates;

/// <summary>
/// 语义化版本（SemVer 2.0）解析与比较：支持可选前缀 v、预发布标记（如 -rc.1），忽略构建元数据（+sha）。
/// </summary>
public sealed class SemanticVersion : IComparable<SemanticVersion>, IEquatable<SemanticVersion>
{
    public int Major { get; }
    public int Minor { get; }
    public int Patch { get; }
    public IReadOnlyList<string> PreRelease { get; }
    public string? BuildMetadata { get; }

    public SemanticVersion(int major, int minor, int patch, IReadOnlyList<string>? preRelease = null, string? buildMetadata = null)
    {
        if (major < 0 || minor < 0 || patch < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(major), "版本号各段不能为负数");
        }

        Major = major;
        Minor = minor;
        Patch = patch;
        PreRelease = preRelease ?? [];
        BuildMetadata = string.IsNullOrEmpty(buildMetadata) ? null : buildMetadata;
    }

    public bool IsPreRelease => PreRelease.Count > 0;

    public static bool TryParse(string? text, out SemanticVersion? version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var raw = text.Trim();
        if (raw.StartsWith('v') || raw.StartsWith('V'))
        {
            raw = raw[1..];
        }

        string? build = null;
        var plusIndex = raw.IndexOf('+');
        if (plusIndex >= 0)
        {
            build = raw[(plusIndex + 1)..];
            raw = raw[..plusIndex];
            if (build.Length == 0)
            {
                return false;
            }
        }

        var preRelease = new List<string>();
        var dashIndex = raw.IndexOf('-');
        if (dashIndex >= 0)
        {
            var pre = raw[(dashIndex + 1)..];
            raw = raw[..dashIndex];
            if (pre.Length == 0)
            {
                return false;
            }

            foreach (var identifier in pre.Split('.'))
            {
                if (identifier.Length == 0 || !IsValidIdentifier(identifier))
                {
                    return false;
                }

                preRelease.Add(identifier);
            }
        }

        var parts = raw.Split('.');
        if (parts.Length != 3)
        {
            return false;
        }

        if (!TryParsePart(parts[0], out var major) ||
            !TryParsePart(parts[1], out var minor) ||
            !TryParsePart(parts[2], out var patch))
        {
            return false;
        }

        version = new SemanticVersion(major, minor, patch, preRelease, build);
        return true;
    }

    public static SemanticVersion? ParseOrDefault(string? text) =>
        TryParse(text, out var version) ? version : null;

    public int CompareTo(SemanticVersion? other)
    {
        if (other is null)
        {
            return 1;
        }

        var core = Major.CompareTo(other.Major);
        if (core != 0) return core;
        core = Minor.CompareTo(other.Minor);
        if (core != 0) return core;
        core = Patch.CompareTo(other.Patch);
        if (core != 0) return core;

        // 有预发布标记的版本低于同版本号的正式版
        if (PreRelease.Count == 0 && other.PreRelease.Count == 0) return 0;
        if (PreRelease.Count == 0) return 1;
        if (other.PreRelease.Count == 0) return -1;

        var count = Math.Min(PreRelease.Count, other.PreRelease.Count);
        for (var i = 0; i < count; i++)
        {
            var left = PreRelease[i];
            var right = other.PreRelease[i];
            var leftNumeric = IsNumeric(left);
            var rightNumeric = IsNumeric(right);
            int result;
            if (leftNumeric && rightNumeric)
            {
                result = BigInteger.Parse(left, CultureInfo.InvariantCulture)
                    .CompareTo(BigInteger.Parse(right, CultureInfo.InvariantCulture));
            }
            else if (leftNumeric)
            {
                result = -1; // 数字标识符优先级低于字母数字标识符
            }
            else if (rightNumeric)
            {
                result = 1;
            }
            else
            {
                result = string.CompareOrdinal(left, right);
            }

            if (result != 0)
            {
                return result;
            }
        }

        return PreRelease.Count.CompareTo(other.PreRelease.Count);
    }

    public bool Equals(SemanticVersion? other) => other is not null && CompareTo(other) == 0;

    public override bool Equals(object? obj) => obj is SemanticVersion other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Major, Minor, Patch, ToString());

    public override string ToString()
    {
        var text = $"{Major}.{Minor}.{Patch}";
        if (PreRelease.Count > 0)
        {
            text += "-" + string.Join('.', PreRelease);
        }

        return text;
    }

    private static bool TryParsePart(string text, out int value)
    {
        value = 0;
        if (text.Length == 0)
        {
            return false;
        }

        foreach (var ch in text)
        {
            if (ch is < '0' or > '9')
            {
                return false;
            }
        }

        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    private static bool IsValidIdentifier(string identifier)
    {
        foreach (var ch in identifier)
        {
            if (!(ch is >= '0' and <= '9' or >= 'A' and <= 'Z' or >= 'a' and <= 'z' or '-'))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsNumeric(string identifier)
    {
        foreach (var ch in identifier)
        {
            if (ch is < '0' or > '9')
            {
                return false;
            }
        }

        return identifier.Length > 0;
    }
}
