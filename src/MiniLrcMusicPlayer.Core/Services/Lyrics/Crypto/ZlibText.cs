using System.IO.Compression;
using System.Text;

namespace MiniLrcMusicPlayer.Core.Services.Lyrics.Crypto;

/// <summary>zlib 解压并解码为 UTF-8 文本（用于 QRC / KRC 解密后的载荷）。</summary>
internal static class ZlibText
{
    /// <summary>解压结果上限，防止异常或恶意载荷无限膨胀。</summary>
    private const int MaxDecompressedBytes = 8 * 1024 * 1024;

    public static string? Inflate(byte[] data, int offset, int count)
    {
        try
        {
            using var source = new MemoryStream(data, offset, count, writable: false);
            using var zlib = new ZLibStream(source, CompressionMode.Decompress);
            using var destination = new MemoryStream();

            var buffer = new byte[16 * 1024];
            int read;
            while ((read = zlib.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (destination.Length + read > MaxDecompressedBytes)
                {
                    return null;
                }

                destination.Write(buffer, 0, read);
            }

            var bytes = destination.GetBuffer().AsSpan(0, (int)destination.Length);
            var preamble = Encoding.UTF8.GetPreamble();
            if (bytes.StartsWith(preamble))
            {
                bytes = bytes[preamble.Length..];
            }

            return Encoding.UTF8.GetString(bytes);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or ArgumentException)
        {
            return null;
        }
    }
}
