using System.Text;
using System.Text.Json;
using MiniLrcMusicPlayer.Core.Models;
using MiniLrcMusicPlayer.Core.Services.Lyrics;
using MiniLrcMusicPlayer.Core.Services.Lyrics.Crypto;
using MiniLrcMusicPlayer.Core.Services.Lyrics.Parsers;

namespace MiniLrcMusicPlayer.Tests;

public class LyricsParsingTests
{
    [Fact]
    public void Lrc_Parses_Timestamps_Offset_And_Multiple_Timestamps()
    {
        var lrc = "[ti:Test]\n[offset:500]\n[00:01.00][00:10.50]Hello\n[00:05.250]World\n[00:05:00]Colon";
        var lines = LrcParser.Parse(lrc);

        Assert.Equal(4, lines.Count);
        Assert.Equal(TimeSpan.FromMilliseconds(500), lines[0].StartTime);
        Assert.Equal("Hello", lines[0].Text);
        Assert.Equal(TimeSpan.FromMilliseconds(4500), lines[1].StartTime);
        Assert.Equal("Colon", lines[1].Text);
        Assert.Equal(TimeSpan.FromMilliseconds(4750), lines[2].StartTime);
        Assert.Equal("World", lines[2].Text);
        Assert.Equal(TimeSpan.FromMilliseconds(10000), lines[3].StartTime);
        Assert.Equal("Hello", lines[3].Text);
    }

    [Fact]
    public void Lrc_Parses_Enhanced_Word_Timestamps()
    {
        var lines = LrcParser.Parse("[00:01.00]<00:01.00>Hello <00:02.00>world");

        var line = Assert.Single(lines);
        Assert.Equal("Hello world", line.Text);
        Assert.Equal(2, line.Words.Count);
        Assert.Equal("Hello ", line.Words[0].Text);
        Assert.Equal(TimeSpan.FromSeconds(1), line.Words[0].StartTime);
        Assert.Equal(TimeSpan.FromSeconds(2), line.Words[0].EndTime);
        Assert.Equal("world", line.Words[1].Text);
    }

    [Fact]
    public void Qrc_Parses_Words_And_Kana_Ruby()
    {
        var qrc = "[ti:test]\n[1000,2000]君(1000,300)の(1300,200)名(1500,300)は(1800,200)\n[kana:1きみ1な]";
        var lines = QrcParser.Parse(qrc);

        var line = Assert.Single(lines);
        Assert.Equal("君の名は", line.Text);
        Assert.Equal(4, line.Words.Count);
        Assert.Equal(1000, line.Words[0].StartTime.TotalMilliseconds);
        Assert.Equal(1300, line.Words[0].EndTime.TotalMilliseconds);
        Assert.Equal(2000, line.Words[3].EndTime.TotalMilliseconds);
        Assert.True(line.HasRuby);
        var spans = line.RubySpans!;
        Assert.Equal(new LyricRubySpan(0, 1, "きみ"), spans[0]);
        Assert.Equal(new LyricRubySpan(2, 1, "な"), spans[1]);
    }

    [Fact]
    public void Kana_Ruby_Strips_Timing_Fragments_From_Reading()
    {
        var tokens = KanaRubyParser.ParseTokens("1き(100,200)み2な");
        Assert.Equal(2, tokens.Count);
        Assert.Equal(new KanaRubyParser.KanaToken(1, "きみ"), tokens[0]);
        Assert.Equal(new KanaRubyParser.KanaToken(2, "な"), tokens[1]);
    }

    [Fact]
    public void Kana_Ruby_Abandons_When_Checksum_Mismatches()
    {
        var lines = QrcParser.Parse("[1000,1000]君の名(1000,500)は(1500,500)\n[kana:2きみ1な]");
        var line = Assert.Single(lines);
        // 基字符只有 君、名 两个，但载荷覆盖数为 3：无法对齐，不应产生任何注音。
        Assert.False(line.HasRuby);
    }

    [Fact]
    public void Kana_Ruby_Counts_Digit_Runs_As_One_Base_Character()
    {
        var lines = QrcParser.Parse("[0,1000]2024年(0,500)へ(500,500)\n[kana:1にせんにじゅうよねん1とし]");
        var line = Assert.Single(lines);
        Assert.True(line.HasRuby);
        Assert.Equal(new LyricRubySpan(0, 4, "にせんにじゅうよねん"), line.RubySpans![0]);
        Assert.Equal(new LyricRubySpan(4, 1, "とし"), line.RubySpans![1]);
        Assert.Equal("2024年へ", line.Text);
    }

    [Fact]
    public void Krc_Parses_Words_And_Language_Blocks()
    {
        var language = new
        {
            content = new object[]
            {
                new { type = 0, lyricContent = new[] { new[] { "ni ", "hao " } } },
                new { type = 1, lyricContent = new[] { new[] { "你好" }, new[] { "//" } } },
            },
        };
        var json = JsonSerializer.Serialize(language);
        var b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
        var krc = $"[1000,2000]<0,500,0>Hello <500,700,0>world\n[3000,1000]<0,400,0>Second\n[language:{b64}]";

        var lines = KrcParser.Parse(krc);

        Assert.Equal(2, lines.Count);
        Assert.Equal("Hello world", lines[0].Text);
        Assert.Equal(2, lines[0].Words.Count);
        Assert.Equal(TimeSpan.FromMilliseconds(1000), lines[0].Words[0].StartTime);
        Assert.Equal(TimeSpan.FromMilliseconds(1500), lines[0].Words[1].StartTime);
        Assert.Equal(TimeSpan.FromMilliseconds(2200), lines[0].Words[1].EndTime);
        Assert.Equal("你好", lines[0].Translation);
        Assert.Equal("ni hao", lines[0].Romanization);
        Assert.Equal("Second", lines[1].Text);
        Assert.Null(lines[1].Translation);
    }

    [Fact]
    public void Krc_Decrypter_RoundTrips()
    {
        const string text = "[1000,1000]<0,500,0>测试歌词";
        var encrypted = EncryptKrc(text);
        Assert.Equal(text, KrcDecrypter.Decrypt(encrypted));
    }

    internal static string EncryptKrc(string text)
    {
        var key = new byte[] { 0x40, 0x47, 0x61, 0x77, 0x5E, 0x32, 0x74, 0x47, 0x51, 0x36, 0x31, 0x2D, 0xCE, 0xD2, 0x6E, 0x69 };
        using var compressed = new MemoryStream();
        using (var zlib = new System.IO.Compression.ZLibStream(compressed, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
        {
            var plain = Encoding.UTF8.GetBytes(text);
            zlib.Write(plain, 0, plain.Length);
        }

        var output = new List<byte>(Encoding.ASCII.GetBytes("krc1"));
        output.AddRange(compressed.ToArray());
        for (var i = 4; i < output.Count; i++)
        {
            output[i] ^= key[(i - 4) % key.Length];
        }

        return Convert.ToBase64String(output.ToArray());
    }

    [Fact]
    public void QrcText_Extracts_Xml_LyricContent()
    {
        var xml = "<QrcInfos><LyricInfo><Lyric_1 LyricType=\"1\" LyricContent=\"[0,100]Hi&#10;[100,200]There\"/></LyricInfo></QrcInfos>";
        var content = QrcText.ExtractLyricContent(xml);
        Assert.Equal("[0,100]Hi\n[100,200]There", content);
    }

    [Fact]
    public void Normalizer_Fills_End_Times_Sorts_And_Drops_Empty_Lines()
    {
        var raw = new List<LyricLine>
        {
            new(TimeSpan.FromSeconds(5), TimeSpan.Zero, "B", []),
            new(TimeSpan.FromSeconds(1), TimeSpan.Zero, "A", []),
            new(TimeSpan.FromSeconds(3), TimeSpan.Zero, "", []),
            new(TimeSpan.FromSeconds(10), TimeSpan.Zero, "C", []),
        };

        var document = LyricsNormalizer.Normalize(raw, LyricsFormat.Lrc, LyricsSourceKind.LocalFile, null, TimeSpan.FromSeconds(30));

        Assert.Equal(3, document.Lines.Count);
        Assert.Equal(LyricsSyncMode.Line, document.SyncMode);
        Assert.Equal("A", document.Lines[0].Text);
        Assert.Equal(TimeSpan.FromSeconds(3), document.Lines[0].EndTime);
        Assert.Equal("B", document.Lines[1].Text);
        Assert.Equal(TimeSpan.FromSeconds(10), document.Lines[1].EndTime);
        Assert.Equal("C", document.Lines[2].Text);
        Assert.Equal(TimeSpan.FromSeconds(30), document.Lines[2].EndTime);
    }

    [Fact]
    public void DocumentBuilder_Merges_Translation_By_Timestamp()
    {
        var payload = new LyricsPayload(
            LyricsFormat.Lrc,
            "[00:01.00]Hello\n[00:05.00]World\n[00:09.00]End\n",
            "[00:01.05]你好\n[00:05.00]世界\n");

        var document = LyricsDocumentBuilder.Build(payload, LyricsSourceKind.Netease, TimeSpan.FromSeconds(20));

        Assert.NotNull(document);
        Assert.Equal("你好", document!.Lines[0].Translation);
        Assert.Equal("世界", document.Lines[1].Translation);
        Assert.Null(document.Lines[2].Translation);
        Assert.Equal(TimeSpan.FromSeconds(20), document.Lines[2].EndTime);
    }

    [Fact]
    public void Japanese_Language_Detection_By_Kana_Or_Ruby()
    {
        var jp = new LyricLine(TimeSpan.Zero, TimeSpan.FromSeconds(1), "君の名は", []);
        var cn = new LyricLine(TimeSpan.Zero, TimeSpan.FromSeconds(1), "你的名字", []);
        var rubyOnly = new LyricLine(TimeSpan.Zero, TimeSpan.FromSeconds(1), "君名", [], RubySpans: [new LyricRubySpan(0, 1, "きみ")]);

        Assert.True(jp.IsJapanese);
        Assert.False(cn.IsJapanese);
        Assert.True(rubyOnly.IsJapanese);
        Assert.True(LyricsLanguage.IsJapanese("カタカナ"));
    }
}
