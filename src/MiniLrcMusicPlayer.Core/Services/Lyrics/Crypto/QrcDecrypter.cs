using System.Text;

namespace MiniLrcMusicPlayer.Core.Services.Lyrics.Crypto;

/// <summary>解密 QQ 音乐 QRC 载荷：hex 文本 → Triple-DES(QQ 变体) → zlib → UTF-8。</summary>
public static class QrcDecrypter
{
    private static readonly byte[] Key = Encoding.ASCII.GetBytes("!@#)(*$%123ZXC!@!@#)(NHL");

    private static readonly object Gate = new();
    private static QqDes.Schedule[]? _schedules;

    private static QqDes.Schedule[] Schedules
    {
        get
        {
            if (_schedules != null)
            {
                return _schedules;
            }

            lock (Gate)
            {
                return _schedules ??= QqDes.CreateDecryptSchedules(Key);
            }
        }
    }

    public static bool LooksLikeHex(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var count = 0;
        foreach (var ch in value)
        {
            if (char.IsWhiteSpace(ch))
            {
                continue;
            }

            var isHex = ch is (>= '0' and <= '9') or (>= 'a' and <= 'f') or (>= 'A' and <= 'F');
            if (!isHex)
            {
                return false;
            }

            count++;
        }

        return count >= 16 && count % 2 == 0;
    }

    /// <summary>解密 QRC 密文；输入不是合法密文时返回 null。</summary>
    public static string? Decrypt(string? encryptedHex)
    {
        if (!LooksLikeHex(encryptedHex))
        {
            return null;
        }

        try
        {
            var compact = new StringBuilder(encryptedHex!.Length);
            foreach (var ch in encryptedHex)
            {
                if (!char.IsWhiteSpace(ch))
                {
                    compact.Append(ch);
                }
            }

            var payload = Convert.FromHexString(compact.ToString());
            if (payload.Length == 0 || payload.Length % QqDes.BlockSize != 0)
            {
                return null;
            }

            var schedules = Schedules;
            var buffer = new byte[QqDes.BlockSize];
            for (var offset = 0; offset < payload.Length; offset += QqDes.BlockSize)
            {
                var block = payload.AsSpan(offset, QqDes.BlockSize);
                QqDes.TransformBlock(block, buffer, schedules);
                buffer.CopyTo(block);
            }

            return ZlibText.Inflate(payload, 0, payload.Length);
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidDataException)
        {
            return null;
        }
    }
}
