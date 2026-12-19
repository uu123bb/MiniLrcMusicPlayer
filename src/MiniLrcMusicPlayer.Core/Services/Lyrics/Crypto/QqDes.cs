using System.Text;

namespace MiniLrcMusicPlayer.Core.Services.Lyrics.Crypto;

/// <summary>
/// QQ 音乐 QRC 载荷使用的 Triple-DES 变体。
/// </summary>
/// <remarks>
/// QQ 音乐客户端对标准 DES 的 S 盒做了两处修改：S2[23] = 15（标准为 14）、S4[53] = 10（标准为 1）。
/// 该协议细节由开源社区整理并记录于 Lyricify.Lyrics.Helper（Apache-2.0，<c>Qrc.DESHelper</c>），
/// 此处按其公开的协议表独立实现：24 字节密钥拆为 K1/K2/K3，变换顺序为 D(K3) → E(K2) → D(K1)。
/// </remarks>
internal static class QqDes
{
    public const int BlockSize = 8;
    public const int KeySize = 24;
    private const int Rounds = 16;
    private const int RoundKeyLength = 6;

    private static readonly byte[] S1 =
    [
        14, 4, 13, 1, 2, 15, 11, 8, 3, 10, 6, 12, 5, 9, 0, 7,
        0, 15, 7, 4, 14, 2, 13, 1, 10, 6, 12, 11, 9, 5, 3, 8,
        4, 1, 14, 8, 13, 6, 2, 11, 15, 12, 9, 7, 3, 10, 5, 0,
        15, 12, 8, 2, 4, 9, 1, 7, 5, 11, 3, 14, 10, 0, 6, 13,
    ];

    private static readonly byte[] S2 =
    [
        15, 1, 8, 14, 6, 11, 3, 4, 9, 7, 2, 13, 12, 0, 5, 10,
        3, 13, 4, 7, 15, 2, 8, 15, 12, 0, 1, 10, 6, 9, 11, 5,
        0, 14, 7, 11, 10, 4, 13, 1, 5, 8, 12, 6, 9, 3, 2, 15,
        13, 8, 10, 1, 3, 15, 4, 2, 11, 6, 7, 12, 0, 5, 14, 9,
    ];

    private static readonly byte[] S3 =
    [
        10, 0, 9, 14, 6, 3, 15, 5, 1, 13, 12, 7, 11, 4, 2, 8,
        13, 7, 0, 9, 3, 4, 6, 10, 2, 8, 5, 14, 12, 11, 15, 1,
        13, 6, 4, 9, 8, 15, 3, 0, 11, 1, 2, 12, 5, 10, 14, 7,
        1, 10, 13, 0, 6, 9, 8, 7, 4, 15, 14, 3, 11, 5, 2, 12,
    ];

    private static readonly byte[] S4 =
    [
        7, 13, 14, 3, 0, 6, 9, 10, 1, 2, 8, 5, 11, 12, 4, 15,
        13, 8, 11, 5, 6, 15, 0, 3, 4, 7, 2, 12, 1, 10, 14, 9,
        10, 6, 9, 0, 12, 11, 7, 13, 15, 1, 3, 14, 5, 2, 8, 4,
        3, 15, 0, 6, 10, 10, 13, 8, 9, 4, 5, 11, 12, 7, 2, 14,
    ];

    private static readonly byte[] S5 =
    [
        2, 12, 4, 1, 7, 10, 11, 6, 8, 5, 3, 15, 13, 0, 14, 9,
        14, 11, 2, 12, 4, 7, 13, 1, 5, 0, 15, 10, 3, 9, 8, 6,
        4, 2, 1, 11, 10, 13, 7, 8, 15, 9, 12, 5, 6, 3, 0, 14,
        11, 8, 12, 7, 1, 14, 2, 13, 6, 15, 0, 9, 10, 4, 5, 3,
    ];

    private static readonly byte[] S6 =
    [
        12, 1, 10, 15, 9, 2, 6, 8, 0, 13, 3, 4, 14, 7, 5, 11,
        10, 15, 4, 2, 7, 12, 9, 5, 6, 1, 13, 14, 0, 11, 3, 8,
        9, 14, 15, 5, 2, 8, 12, 3, 7, 0, 4, 10, 1, 13, 11, 6,
        4, 3, 2, 12, 9, 5, 15, 10, 11, 14, 1, 7, 6, 0, 8, 13,
    ];

    private static readonly byte[] S7 =
    [
        4, 11, 2, 14, 15, 0, 8, 13, 3, 12, 9, 7, 5, 10, 6, 1,
        13, 0, 11, 7, 4, 9, 1, 10, 14, 3, 5, 12, 2, 15, 8, 6,
        1, 4, 11, 13, 12, 3, 7, 14, 10, 15, 6, 8, 0, 5, 9, 2,
        6, 11, 13, 8, 1, 4, 10, 7, 9, 5, 0, 15, 14, 2, 3, 12,
    ];

    private static readonly byte[] S8 =
    [
        13, 2, 8, 4, 6, 15, 11, 1, 10, 9, 3, 14, 5, 0, 12, 7,
        1, 15, 13, 8, 10, 3, 7, 4, 12, 5, 6, 11, 0, 14, 9, 2,
        7, 11, 4, 1, 9, 12, 14, 2, 0, 6, 10, 13, 15, 3, 5, 8,
        2, 1, 14, 7, 4, 10, 8, 13, 15, 12, 9, 0, 3, 5, 6, 11,
    ];

    private static readonly int[] Shifts = [1, 1, 2, 2, 2, 2, 2, 2, 1, 2, 2, 2, 2, 2, 2, 1];

    private static readonly int[] Pc1Left =
    [
        56, 48, 40, 32, 24, 16, 8, 0, 57, 49, 41, 33, 25, 17,
        9, 1, 58, 50, 42, 34, 26, 18, 10, 2, 59, 51, 43, 35,
    ];

    private static readonly int[] Pc1Right =
    [
        62, 54, 46, 38, 30, 22, 14, 6, 61, 53, 45, 37, 29, 21,
        13, 5, 60, 52, 44, 36, 28, 20, 12, 4, 27, 19, 11, 3,
    ];

    private static readonly int[] Pc2 =
    [
        13, 16, 10, 23, 0, 4, 2, 27, 14, 5, 20, 9, 22, 18, 11, 3,
        25, 7, 15, 6, 26, 19, 12, 1, 40, 51, 30, 36, 46, 54, 29, 39,
        50, 44, 32, 47, 43, 48, 38, 55, 33, 52, 45, 41, 49, 35, 28, 31,
    ];

    internal sealed class Schedule
    {
        public readonly byte[][] Keys = new byte[Rounds][];
        public Schedule() { for (var i = 0; i < Rounds; i++) Keys[i] = new byte[RoundKeyLength]; }
    }

    /// <summary>为 24 字节密钥构造解密方向的三个子密钥表。</summary>
    public static Schedule[] CreateDecryptSchedules(ReadOnlySpan<byte> key)
    {
        if (key.Length != KeySize)
        {
            throw new ArgumentException("QRC 密钥长度必须为 24 字节。", nameof(key));
        }

        return
        [
            BuildSchedule(key.Slice(16, 8), encrypt: false), // K3，首先执行
            BuildSchedule(key.Slice(8, 8), encrypt: true),   // K2
            BuildSchedule(key.Slice(0, 8), encrypt: false),  // K1
        ];
    }

    public static void TransformBlock(ReadOnlySpan<byte> input, Span<byte> output, Schedule[] schedules)
    {
        Span<uint> state = stackalloc uint[2];
        foreach (var schedule in schedules)
        {
            Crypt(input, output, schedule);
            input = output;
        }
    }

    private static Schedule BuildSchedule(ReadOnlySpan<byte> key, bool encrypt)
    {
        var schedule = new Schedule();
        uint left = 0, right = 0;
        for (int i = 0, shift = 31; i < Pc1Left.Length; i++, shift--)
        {
            left |= InputBit(key, Pc1Left[i], shift);
        }

        for (int i = 0, shift = 31; i < Pc1Right.Length; i++, shift--)
        {
            right |= InputBit(key, Pc1Right[i], shift);
        }

        for (var round = 0; round < Rounds; round++)
        {
            var rotation = Shifts[round];
            left = ((left << rotation) | (left >> (28 - rotation))) & 0xFFFFFFF0u;
            right = ((right << rotation) | (right >> (28 - rotation))) & 0xFFFFFFF0u;

            var roundKey = encrypt ? schedule.Keys[round] : schedule.Keys[Rounds - 1 - round];
            Array.Clear(roundKey);
            var bit = 0;
            for (; bit < 24; bit++)
            {
                roundKey[bit / 8] |= BitR(left, Pc2[bit], 7 - bit % 8);
            }

            for (; bit < Pc2.Length; bit++)
            {
                roundKey[bit / 8] |= BitR(right, Pc2[bit] - 27, 7 - bit % 8);
            }
        }

        return schedule;
    }

    private static void Crypt(ReadOnlySpan<byte> input, Span<byte> output, Schedule schedule)
    {
        Span<uint> state = stackalloc uint[2];
        // 初始置换 IP
        state[0] =
            InputBit(input, 57, 31) | InputBit(input, 49, 30) | InputBit(input, 41, 29) | InputBit(input, 33, 28) |
            InputBit(input, 25, 27) | InputBit(input, 17, 26) | InputBit(input, 9, 25) | InputBit(input, 1, 24) |
            InputBit(input, 59, 23) | InputBit(input, 51, 22) | InputBit(input, 43, 21) | InputBit(input, 35, 20) |
            InputBit(input, 27, 19) | InputBit(input, 19, 18) | InputBit(input, 11, 17) | InputBit(input, 3, 16) |
            InputBit(input, 61, 15) | InputBit(input, 53, 14) | InputBit(input, 45, 13) | InputBit(input, 37, 12) |
            InputBit(input, 29, 11) | InputBit(input, 21, 10) | InputBit(input, 13, 9) | InputBit(input, 5, 8) |
            InputBit(input, 63, 7) | InputBit(input, 55, 6) | InputBit(input, 47, 5) | InputBit(input, 39, 4) |
            InputBit(input, 31, 3) | InputBit(input, 23, 2) | InputBit(input, 15, 1) | InputBit(input, 7, 0);
        state[1] =
            InputBit(input, 56, 31) | InputBit(input, 48, 30) | InputBit(input, 40, 29) | InputBit(input, 32, 28) |
            InputBit(input, 24, 27) | InputBit(input, 16, 26) | InputBit(input, 8, 25) | InputBit(input, 0, 24) |
            InputBit(input, 58, 23) | InputBit(input, 50, 22) | InputBit(input, 42, 21) | InputBit(input, 34, 20) |
            InputBit(input, 26, 19) | InputBit(input, 18, 18) | InputBit(input, 10, 17) | InputBit(input, 2, 16) |
            InputBit(input, 60, 15) | InputBit(input, 52, 14) | InputBit(input, 44, 13) | InputBit(input, 36, 12) |
            InputBit(input, 28, 11) | InputBit(input, 20, 10) | InputBit(input, 12, 9) | InputBit(input, 4, 8) |
            InputBit(input, 62, 7) | InputBit(input, 54, 6) | InputBit(input, 46, 5) | InputBit(input, 38, 4) |
            InputBit(input, 30, 3) | InputBit(input, 22, 2) | InputBit(input, 14, 1) | InputBit(input, 6, 0);

        for (var round = 0; round < Rounds - 1; round++)
        {
            var previous = state[1];
            state[1] = Feistel(state[1], schedule.Keys[round]) ^ state[0];
            state[0] = previous;
        }

        state[0] = Feistel(state[1], schedule.Keys[Rounds - 1]) ^ state[0];

        // 逆初始置换 FP
        output[3] = (byte)(BitR(state[1], 7, 7) | BitR(state[0], 7, 6) | BitR(state[1], 15, 5) |
                            BitR(state[0], 15, 4) | BitR(state[1], 23, 3) | BitR(state[0], 23, 2) |
                            BitR(state[1], 31, 1) | BitR(state[0], 31, 0));
        output[2] = (byte)(BitR(state[1], 6, 7) | BitR(state[0], 6, 6) | BitR(state[1], 14, 5) |
                            BitR(state[0], 14, 4) | BitR(state[1], 22, 3) | BitR(state[0], 22, 2) |
                            BitR(state[1], 30, 1) | BitR(state[0], 30, 0));
        output[1] = (byte)(BitR(state[1], 5, 7) | BitR(state[0], 5, 6) | BitR(state[1], 13, 5) |
                            BitR(state[0], 13, 4) | BitR(state[1], 21, 3) | BitR(state[0], 21, 2) |
                            BitR(state[1], 29, 1) | BitR(state[0], 29, 0));
        output[0] = (byte)(BitR(state[1], 4, 7) | BitR(state[0], 4, 6) | BitR(state[1], 12, 5) |
                            BitR(state[0], 12, 4) | BitR(state[1], 20, 3) | BitR(state[0], 20, 2) |
                            BitR(state[1], 28, 1) | BitR(state[0], 28, 0));
        output[7] = (byte)(BitR(state[1], 3, 7) | BitR(state[0], 3, 6) | BitR(state[1], 11, 5) |
                            BitR(state[0], 11, 4) | BitR(state[1], 19, 3) | BitR(state[0], 19, 2) |
                            BitR(state[1], 27, 1) | BitR(state[0], 27, 0));
        output[6] = (byte)(BitR(state[1], 2, 7) | BitR(state[0], 2, 6) | BitR(state[1], 10, 5) |
                            BitR(state[0], 10, 4) | BitR(state[1], 18, 3) | BitR(state[0], 18, 2) |
                            BitR(state[1], 26, 1) | BitR(state[0], 26, 0));
        output[5] = (byte)(BitR(state[1], 1, 7) | BitR(state[0], 1, 6) | BitR(state[1], 9, 5) |
                            BitR(state[0], 9, 4) | BitR(state[1], 17, 3) | BitR(state[0], 17, 2) |
                            BitR(state[1], 25, 1) | BitR(state[0], 25, 0));
        output[4] = (byte)(BitR(state[1], 0, 7) | BitR(state[0], 0, 6) | BitR(state[1], 8, 5) |
                            BitR(state[0], 8, 4) | BitR(state[1], 16, 3) | BitR(state[0], 16, 2) |
                            BitR(state[1], 24, 1) | BitR(state[0], 24, 0));
    }

    private static uint Feistel(uint state, byte[] roundKey)
    {
        // 扩展置换 E
        var high = BitL(state, 31, 0) | ((state & 0xF0000000u) >> 1) | BitL(state, 4, 5) |
                   BitL(state, 3, 6) | ((state & 0xF000000u) >> 3) | BitL(state, 8, 11) |
                   BitL(state, 7, 12) | ((state & 0xF00000u) >> 5) | BitL(state, 12, 17) |
                   BitL(state, 11, 18) | ((state & 0xF0000u) >> 7) | BitL(state, 16, 23);
        var low = BitL(state, 15, 0) | ((state & 0xF000u) << 15) | BitL(state, 20, 5) |
                  BitL(state, 19, 6) | ((state & 0xF00u) << 13) | BitL(state, 24, 11) |
                  BitL(state, 23, 12) | ((state & 0xF0u) << 11) | BitL(state, 28, 17) |
                  BitL(state, 27, 18) | ((state & 0xFu) << 9) | BitL(state, 0, 23);

        Span<byte> expanded = stackalloc byte[RoundKeyLength];
        expanded[0] = (byte)((byte)((high >> 24) & 0xFF) ^ roundKey[0]);
        expanded[1] = (byte)((byte)((high >> 16) & 0xFF) ^ roundKey[1]);
        expanded[2] = (byte)((byte)((high >> 8) & 0xFF) ^ roundKey[2]);
        expanded[3] = (byte)((byte)((low >> 24) & 0xFF) ^ roundKey[3]);
        expanded[4] = (byte)((byte)((low >> 16) & 0xFF) ^ roundKey[4]);
        expanded[5] = (byte)((byte)((low >> 8) & 0xFF) ^ roundKey[5]);

        // S 盒代换
        state = (uint)((S1[SBoxIndex((byte)(expanded[0] >> 2))] << 28) |
                       (S2[SBoxIndex((byte)(((expanded[0] & 3) << 4) | (expanded[1] >> 4)))] << 24) |
                       (S3[SBoxIndex((byte)(((expanded[1] & 0xF) << 2) | (expanded[2] >> 6)))] << 20) |
                       (S4[SBoxIndex((byte)(expanded[2] & 0x3F))] << 16) |
                       (S5[SBoxIndex((byte)(expanded[3] >> 2))] << 12) |
                       (S6[SBoxIndex((byte)(((expanded[3] & 3) << 4) | (expanded[4] >> 4)))] << 8) |
                       (S7[SBoxIndex((byte)(((expanded[4] & 0xF) << 2) | (expanded[5] >> 6)))] << 4) |
                       S8[SBoxIndex((byte)(expanded[5] & 0x3F))]);

        // 置换 P
        return BitL(state, 15, 0) | BitL(state, 6, 1) | BitL(state, 19, 2) |
               BitL(state, 20, 3) | BitL(state, 28, 4) | BitL(state, 11, 5) |
               BitL(state, 27, 6) | BitL(state, 16, 7) | BitL(state, 0, 8) |
               BitL(state, 14, 9) | BitL(state, 22, 10) | BitL(state, 25, 11) |
               BitL(state, 4, 12) | BitL(state, 17, 13) | BitL(state, 30, 14) |
               BitL(state, 9, 15) | BitL(state, 1, 16) | BitL(state, 7, 17) |
               BitL(state, 23, 18) | BitL(state, 13, 19) | BitL(state, 31, 20) |
               BitL(state, 26, 21) | BitL(state, 2, 22) | BitL(state, 8, 23) |
               BitL(state, 18, 24) | BitL(state, 12, 25) | BitL(state, 29, 26) |
               BitL(state, 5, 27) | BitL(state, 21, 28) | BitL(state, 10, 29) |
               BitL(state, 3, 30) | BitL(state, 24, 31);
    }

    // 以下位操作沿用 QQ 音乐参考实现的大端位编号：输入字节 0 的最高位编号为 0。

    private static uint InputBit(ReadOnlySpan<byte> source, int bit, int shift) =>
        (uint)(((source[bit / 32 * 4 + 3 - bit % 32 / 8] >> (7 - bit % 8)) & 1) << shift);

    private static byte BitR(uint value, int bit, int shift) =>
        (byte)(((value >> (31 - bit)) & 1) << shift);

    private static uint BitL(uint value, int bit, int shift) =>
        ((value << bit) & 0x80000000u) >> shift;

    private static uint SBoxIndex(byte value) =>
        (uint)((value & 0x20) | ((value & 0x1F) >> 1) | ((value & 1) << 4));
}
