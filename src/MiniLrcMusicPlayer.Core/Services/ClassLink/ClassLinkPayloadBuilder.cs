using MiniLrcMusicPlayer.Core.Models;

namespace MiniLrcMusicPlayer.Core.Services.ClassLink;

/// <summary>把播放器的领域模型转换为 ClassLink v1 协议消息。</summary>
public static class ClassLinkPayloadBuilder
{
    public static ClassLinkTrackMessage BuildTrack(Track track)
    {
        var artists = track.Artist
            .Split(['/', '、', ';', '&'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(name => name.Length > 0)
            .Select(name => new ClassLinkArtistMessage { Name = name })
            .ToArray();

        return new ClassLinkTrackMessage
        {
            Id = track.Id,
            Source = "local",
            Title = track.DisplayTitle,
            Artists = artists.Length > 0 ? artists : [new ClassLinkArtistMessage { Name = string.Empty }],
            Album = new ClassLinkAlbumMessage { Name = track.Album },
            Duration = (long)Math.Round(Math.Max(0, track.DurationMs)),
        };
    }

    public static ClassLinkLyricsMessage BuildLyrics(LyricsDocument? document, bool isLoading, long revision)
    {
        if (isLoading)
        {
            return new ClassLinkLyricsMessage { Status = "loading", Revision = revision };
        }

        if (document == null || document.Lines.Count == 0)
        {
            return new ClassLinkLyricsMessage { Status = "none", Revision = revision };
        }

        return new ClassLinkLyricsMessage
        {
            Status = "ready",
            Revision = revision,
            Source = document.Source.ClassLinkName(),
            Format = document.Format.ClassLinkName(),
            Platform = document.Source.ClassLinkName(),
            Lines = document.Lines.Select(BuildLyricLine).ToArray(),
        };
    }

    public static ClassLinkLyricLineMessage BuildLyricLine(LyricLine line)
    {
        var startMs = line.StartTime.TotalMilliseconds;
        var endMs = line.EndTime.TotalMilliseconds;
        var words = new List<ClassLinkLyricWordMessage>();

        if (line.Words.Count > 0)
        {
            var charOffset = 0;
            foreach (var word in line.Words)
            {
                var wordStart = word.StartTime.TotalMilliseconds;
                var wordEnd = word.EndTime.TotalMilliseconds;
                words.Add(new ClassLinkLyricWordMessage
                {
                    StartTime = wordStart,
                    EndTime = wordEnd,
                    Word = word.Text,
                    Ruby = BuildWordRuby(line.RubySpans, charOffset, word.Text.Length, wordStart, wordEnd),
                });
                charOffset += word.Text.Length;
            }
        }
        else
        {
            // LRC 行级歌词：整行作为单个 word，ClassLink 端据此做整行扫光。
            words.Add(new ClassLinkLyricWordMessage
            {
                StartTime = startMs,
                EndTime = endMs,
                Word = line.Text,
            });
        }

        return new ClassLinkLyricLineMessage
        {
            Words = words,
            TranslatedLyric = line.Translation ?? string.Empty,
            RomanLyric = line.Romanization ?? string.Empty,
            StartTime = startMs,
            EndTime = endMs,
            IsBG = line.IsBackground,
            IsDuet = line.IsDuet,
        };
    }

    /// <summary>把锚定在整行文本上的 Ruby 片段分配给对应的逐字 word。</summary>
    private static IReadOnlyList<ClassLinkLyricRubyMessage>? BuildWordRuby(
        IReadOnlyList<LyricRubySpan>? spans,
        int wordCharStart,
        int wordCharLength,
        double wordStartMs,
        double wordEndMs)
    {
        if (spans is not { Count: > 0 } || wordCharLength <= 0)
        {
            return null;
        }

        List<ClassLinkLyricRubyMessage>? result = null;
        var wordCharEnd = wordCharStart + wordCharLength;
        foreach (var span in spans)
        {
            // 逐字歌词的 word 拼接即整行文本，因此每个注音片段的起点恰好落在一个 word 内。
            if (span.BaseStart < wordCharStart || span.BaseStart >= wordCharEnd)
            {
                continue;
            }

            result ??= [];
            result.Add(new ClassLinkLyricRubyMessage
            {
                StartTime = wordStartMs,
                EndTime = wordEndMs,
                Word = span.Reading,
            });
        }

        return result;
    }

    public static ClassLinkPlaybackMessage BuildPlayback(PlaybackSnapshot snapshot, double lyricOffsetMs, long nowUnixMs) => new()
    {
        PositionMs = Math.Max(0, snapshot.Position.TotalMilliseconds),
        State = snapshot.IsPlaying ? "playing" : "paused",
        Speed = snapshot.Speed,
        LyricOffsetMs = lyricOffsetMs,
        SentAtUnixMs = nowUnixMs,
    };
}
