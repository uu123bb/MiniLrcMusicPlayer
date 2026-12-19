using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MiniLrcMusicPlayer.Core.Services;

/// <summary>带容错的 JSON 文件读写：读取失败时回退默认值，写入使用临时文件 + 替换。</summary>
public static class JsonFile
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    private static readonly object Gate = new();

    public static T Load<T>(string path, Func<T> defaultFactory)
    {
        try
        {
            if (!File.Exists(path))
            {
                return defaultFactory();
            }

            var json = File.ReadAllText(path, Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(json))
            {
                return defaultFactory();
            }

            return JsonSerializer.Deserialize<T>(json, Options) ?? defaultFactory();
        }
        catch
        {
            // 损坏的配置文件不应阻止应用启动。
            return defaultFactory();
        }
    }

    public static void Save<T>(string path, T value)
    {
        lock (Gate)
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var json = JsonSerializer.Serialize(value, Options);
            var temp = path + ".tmp";
            File.WriteAllText(temp, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(temp, path, overwrite: true);
        }
    }
}
