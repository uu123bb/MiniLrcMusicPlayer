namespace MiniLrcMusicPlayer.Core.Services.Lyrics.Crypto;

/// <summary>解密酷狗 KRC 载荷：Base64 → 跳过 4 字节 "krc1" 魔数 → 循环 XOR → zlib → UTF-8。</summary>
public static class KrcDecrypter
{
    private static readonly byte[] Key =
    [
        0x40, 0x47, 0x61, 0x77, 0x5E, 0x32, 0x74, 0x47,
        0x51, 0x36, 0x31, 0x2D, 0xCE, 0xD2, 0x6E, 0x69,
    ];

    private const int MagicLength = 4;

    public static string? Decrypt(string? encryptedBase64)
    {
        if (string.IsNullOrWhiteSpace(encryptedBase64))
        {
            return null;
        }

        try
        {
            var payload = Convert.FromBase64String(encryptedBase64.Trim());
            if (payload.Length <= MagicLength)
            {
                return null;
            }

            for (var i = MagicLength; i < payload.Length; i++)
            {
                payload[i] ^= Key[(i - MagicLength) % Key.Length];
            }

            return ZlibText.Inflate(payload, MagicLength, payload.Length - MagicLength);
        }
        catch (Exception ex) when (ex is FormatException or InvalidDataException)
        {
            return null;
        }
    }
}
