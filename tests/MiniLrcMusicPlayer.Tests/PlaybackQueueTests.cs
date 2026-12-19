using MiniLrcMusicPlayer.Core.Models;
using MiniLrcMusicPlayer.Core.Services;
using MiniLrcMusicPlayer.Core.Services.Playback;

namespace MiniLrcMusicPlayer.Tests;

public class PlaybackQueueTests
{
    private static readonly string[] Tracks = ["a", "b", "c", "d", "e"];
    private static double One(string _) => 1.0;

    [Fact]
    public void Sequential_Plays_In_Order_And_Stops_At_End()
    {
        var queue = new PlaybackQueue(new Random(1));
        queue.SetContext(Tracks, "a", PlayMode.Sequential);

        Assert.Equal("b", queue.MoveNext(One));
        Assert.Equal("c", queue.MoveNext(One));
        Assert.Equal("d", queue.MoveNext(One));
        Assert.Equal("e", queue.MoveNext(One));
        Assert.Null(queue.MoveNext(One));
        Assert.Equal("e", queue.CurrentTrackId);
    }

    [Fact]
    public void Loop_Wraps_Around()
    {
        var queue = new PlaybackQueue(new Random(1));
        queue.SetContext(Tracks, "d", PlayMode.Loop);

        Assert.Equal("e", queue.MoveNext(One));
        Assert.Equal("a", queue.MoveNext(One));
        Assert.Equal("e", queue.MovePrevious());
        Assert.Equal("d", queue.MovePrevious());
    }

    [Fact]
    public void RepeatOne_Always_Returns_Current()
    {
        var queue = new PlaybackQueue(new Random(1));
        queue.SetContext(Tracks, "c", PlayMode.RepeatOne);

        Assert.Equal("c", queue.MoveNext(One));
        Assert.Equal("c", queue.MovePrevious());
    }

    [Fact]
    public void Sequential_Previous_At_First_Restarts_Current()
    {
        var queue = new PlaybackQueue(new Random(1));
        queue.SetContext(Tracks, "a", PlayMode.Sequential);

        Assert.Equal("a", queue.MovePrevious());
        Assert.Equal("a", queue.CurrentTrackId);
    }

    [Fact]
    public void Shuffle_Plays_Each_Track_Once_Per_Cycle()
    {
        var queue = new PlaybackQueue(new Random(42));
        queue.SetContext(Tracks, "a", PlayMode.Shuffle);

        var firstCycle = new List<string> { "a" };
        for (var i = 1; i < Tracks.Length; i++)
        {
            firstCycle.Add(queue.MoveNext(One)!);
        }

        Assert.Equal(Tracks.OrderBy(x => x), firstCycle.OrderBy(x => x));
        Assert.Equal(Tracks.Length, firstCycle.Distinct().Count());

        // 下一轮：全部 5 首各出现一次，且第一首不与上一轮末尾重复
        var secondCycle = new List<string>();
        for (var i = 0; i < Tracks.Length; i++)
        {
            secondCycle.Add(queue.MoveNext(One)!);
        }

        Assert.Equal(Tracks.OrderBy(x => x), secondCycle.OrderBy(x => x));
        Assert.NotEqual(firstCycle[^1], secondCycle[0]);
    }

    [Fact]
    public void Shuffle_With_Two_Tracks_Never_Repeats_At_Boundary()
    {
        var queue = new PlaybackQueue(new Random(7));
        queue.SetContext(["x", "y"], "x", PlayMode.Shuffle);

        var current = "x";
        for (var i = 0; i < 30; i++)
        {
            var next = queue.MoveNext(One);
            Assert.NotNull(next);
            Assert.NotEqual(current, next);
            current = next!;
        }
    }

    [Fact]
    public void Shuffle_Previous_Goes_Back_Through_History()
    {
        var queue = new PlaybackQueue(new Random(3));
        queue.SetContext(Tracks, "a", PlayMode.Shuffle);

        var n1 = queue.MoveNext(One)!;
        var n2 = queue.MoveNext(One)!;

        Assert.Equal(n1, queue.MovePrevious());
        Assert.Equal("a", queue.MovePrevious());
        Assert.Equal("a", queue.MovePrevious()); // 历史为空时重播当前
        Assert.Equal(n1, queue.MoveNext(One));   // 之后又能沿原顺序前进
    }

    [Fact]
    public void Single_Track_Repeats_In_Random_Modes()
    {
        var queue = new PlaybackQueue(new Random(1));
        queue.SetContext(["solo"], null, PlayMode.WeightedRandom, One);

        Assert.Equal("solo", queue.MoveNext(One));
        Assert.Equal("solo", queue.MoveNext(One));
        Assert.Equal("solo", queue.MovePrevious());
    }

    [Fact]
    public void Weighted_Random_Respects_Weights_Across_Many_Cycles()
    {
        var ids = new[] { "heavy", "light1", "light2" };
        var weights = new Dictionary<string, double> { ["heavy"] = 3.0, ["light1"] = 1.0, ["light2"] = 1.0 };

        var heavyFirst = 0;
        const int trials = 4000;
        var random = new Random(123456);
        for (var i = 0; i < trials; i++)
        {
            var queue = new PlaybackQueue(random);
            queue.SetContext(ids, null, PlayMode.WeightedRandom, id => weights[id]);
            var first = queue.MoveNext(id => weights[id]);
            if (first == "heavy")
            {
                heavyFirst++;
            }
        }

        var ratio = heavyFirst / (double)trials;
        // 理论首曲概率 = 3 / (3 + 1 + 1) = 0.6
        Assert.InRange(ratio, 0.56, 0.64);
    }

    [Fact]
    public void Weighted_Random_Cycle_Is_Permutation_And_Avoids_Immediate_Repeat()
    {
        var ids = new[] { "a", "b", "c", "d" };
        var queue = new PlaybackQueue(new Random(99));
        queue.SetContext(ids, "a", PlayMode.WeightedRandom, One);

        var previous = "a";
        for (var cycle = 0; cycle < 5; cycle++)
        {
            var startCount = cycle == 0 ? 1 : 0;
            var seen = new List<string>();
            if (cycle == 0)
            {
                seen.Add("a");
            }

            for (var i = startCount; i < ids.Length; i++)
            {
                var next = queue.MoveNext(One)!;
                if (i == 0 && cycle > 0)
                {
                    Assert.NotEqual(previous, next);
                }

                seen.Add(next);
                previous = next;
            }

            Assert.Equal(ids.OrderBy(x => x), seen.OrderBy(x => x));
        }
    }

    [Fact]
    public void Switching_Between_Random_Modes_Keeps_Current_First()
    {
        var queue = new PlaybackQueue(new Random(5));
        queue.SetContext(Tracks, "c", PlayMode.Shuffle);
        queue.SetMode(PlayMode.WeightedRandom, One);
        Assert.Equal("c", queue.CurrentTrackId);

        var next = queue.MoveNext(One);
        Assert.NotNull(next);
        Assert.NotEqual("c", next);
    }

    [Fact]
    public void SyncTracks_Removes_Missing_Ids_And_Clears_Current()
    {
        var queue = new PlaybackQueue(new Random(1));
        queue.SetContext(Tracks, "c", PlayMode.Loop);

        queue.SyncTracks(["a", "b", "d", "e"]);
        Assert.Null(queue.CurrentTrackId);
        Assert.Equal(["a", "b", "d", "e"], queue.TrackIds);
        Assert.Equal("a", queue.MoveNext(One));
    }
}

public class PlaybackStatsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "MiniLrcStats_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch
        {
        }
    }

    [Fact]
    public void RecordPlay_Decays_Weight_With_Floor()
    {
        var stats = new PlaybackStatsService(new AppPaths(_root));
        Assert.Equal(1.0, stats.GetWeight("t1"), 6);

        stats.RecordPlay("t1");
        Assert.Equal(0.55, stats.GetWeight("t1"), 6);

        for (var i = 0; i < 30; i++)
        {
            stats.RecordPlay("t1");
        }

        Assert.True(stats.GetWeight("t1") >= PlaybackStatsService.MinWeight - 1e-9);
        Assert.Equal(31, stats.GetStat("t1")!.PlayCount);
    }

    [Fact]
    public void Low_Weights_Are_Boosted_When_All_Below_Threshold()
    {
        var stats = new PlaybackStatsService(new AppPaths(_root));
        // 1.0 → 0.55 → 0.3025 → 0.166375 → 0.09150625 (< 0.10 触发 ×4)
        stats.RecordPlay("t1");
        stats.RecordPlay("t1");
        stats.RecordPlay("t1");
        stats.RecordPlay("t1");

        Assert.Equal(0.09150625 * 4, stats.GetWeight("t1"), 6);
    }

    [Fact]
    public void EarlySkip_Decays_Weight_And_Persists()
    {
        var paths = new AppPaths(_root);
        var stats = new PlaybackStatsService(paths);
        stats.RecordPlay("t1"); // 0.55
        stats.RecordEarlySkip("t1"); // 0.385

        Assert.Equal(0.385, stats.GetWeight("t1"), 6);
        Assert.Equal(1, stats.GetStat("t1")!.EarlySkipCount);

        var reloaded = new PlaybackStatsService(paths);
        Assert.Equal(0.385, reloaded.GetWeight("t1"), 6);
    }
}
