using MiniLrcMusicPlayer.Core.Models;
using MiniLrcMusicPlayer.Core.Services;

namespace MiniLrcMusicPlayer.Tests;

public sealed class BatchOperationsTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "MiniLrcBatchTests_" + Guid.NewGuid().ToString("N"));
    private readonly AppPaths _paths;

    public BatchOperationsTests()
    {
        Directory.CreateDirectory(_tempRoot);
        _paths = new AppPaths(_tempRoot);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
        catch
        {
            // ignore
        }
    }

    // ------------------------------------------------------------------ PlaylistService.RemoveTracks

    [Fact]
    public void Playlist_RemoveTracks_Removes_Selected_And_Clears_Cover_Reference()
    {
        var service = new PlaylistService(_paths);
        var playlist = service.Create("集合");
        service.AddTracks(playlist.Id, ["a", "b", "c", "d"]);
        Assert.True(service.SetCoverFromTrack(playlist.Id, "b"));

        var removed = service.RemoveTracks(playlist.Id, ["b", "d", "not-exist"]);

        Assert.Equal(2, removed);
        var after = service.GetById(playlist.Id)!;
        Assert.Equal(new[] { "a", "c" }, after.TrackIds);
        Assert.Equal(PlaylistCoverMode.None, after.Cover.Mode);
        Assert.Null(after.Cover.TrackId);

        var reloaded = new PlaylistService(_paths).GetById(playlist.Id)!;
        Assert.Equal(new[] { "a", "c" }, reloaded.TrackIds);
    }

    [Fact]
    public void Playlist_RemoveTracks_Keeps_Cover_When_Referenced_Track_Not_Removed()
    {
        var service = new PlaylistService(_paths);
        var playlist = service.Create();
        service.AddTracks(playlist.Id, ["a", "b", "c"]);
        service.SetCoverFromTrack(playlist.Id, "c");

        Assert.Equal(1, service.RemoveTracks(playlist.Id, ["a"]));

        var after = service.GetById(playlist.Id)!;
        Assert.Equal(new[] { "b", "c" }, after.TrackIds);
        Assert.Equal(PlaylistCoverMode.Track, after.Cover.Mode);
        Assert.Equal("c", after.Cover.TrackId);
    }

    [Fact]
    public void Playlist_RemoveTrack_Wrapper_And_Unknown_Cases()
    {
        var service = new PlaylistService(_paths);
        var playlist = service.Create();
        service.AddTracks(playlist.Id, ["a", "b"]);

        Assert.True(service.RemoveTrack(playlist.Id, "a"));
        Assert.False(service.RemoveTrack(playlist.Id, "a"));
        Assert.Equal(0, service.RemoveTracks(playlist.Id, []));
        Assert.Equal(0, service.RemoveTracks(playlist.Id, ["a", " "]));
        Assert.Equal(0, service.RemoveTracks("missing", ["b"]));
        Assert.Equal(0, service.RemoveTracks(playlist.Id, ["zzz"]));
        Assert.Equal(new[] { "b" }, service.GetById(playlist.Id)!.TrackIds);
    }

    // ------------------------------------------------------------------ PlaylistService.MoveTracks

    [Fact]
    public void Playlist_MoveTracks_Moves_Discontiguous_Selection_One_Step()
    {
        var service = new PlaylistService(_paths);
        var playlist = service.Create();
        service.AddTracks(playlist.Id, ["a", "b", "c", "d", "e"]);

        Assert.True(service.MoveTracks(playlist.Id, ["b", "d"], -1));
        Assert.Equal(new[] { "b", "a", "d", "c", "e" }, service.GetById(playlist.Id)!.TrackIds);

        var other = service.Create();
        service.AddTracks(other.Id, ["a", "b", "c", "d"]);
        Assert.True(service.MoveTracks(other.Id, ["a", "c"], 1));
        Assert.Equal(new[] { "b", "a", "d", "c" }, service.GetById(other.Id)!.TrackIds);

        // 持久化：重新加载后顺序一致
        var reloaded = new PlaylistService(_paths).GetById(other.Id)!;
        Assert.Equal(new[] { "b", "a", "d", "c" }, reloaded.TrackIds);
    }

    [Fact]
    public void Playlist_MoveTracks_Moves_Contiguous_Block_Together()
    {
        var service = new PlaylistService(_paths);
        var playlist = service.Create();
        service.AddTracks(playlist.Id, ["a", "b", "c", "d", "e"]);

        Assert.True(service.MoveTracks(playlist.Id, ["b", "c"], -1));
        Assert.Equal(new[] { "b", "c", "a", "d", "e" }, service.GetById(playlist.Id)!.TrackIds);

        Assert.True(service.MoveTracks(playlist.Id, ["b", "c"], 1));
        Assert.Equal(new[] { "a", "b", "c", "d", "e" }, service.GetById(playlist.Id)!.TrackIds);
    }

    [Fact]
    public void Playlist_MoveTracks_Respects_Boundaries_And_No_Op_Cases()
    {
        var service = new PlaylistService(_paths);
        var playlist = service.Create();
        service.AddTracks(playlist.Id, ["a", "b", "c"]);

        Assert.False(service.MoveTracks(playlist.Id, ["a"], -1));
        Assert.False(service.MoveTracks(playlist.Id, ["c"], 1));
        Assert.False(service.MoveTracks(playlist.Id, ["a", "b", "c"], -1));
        Assert.False(service.MoveTracks(playlist.Id, ["a", "b", "c"], 1));
        Assert.False(service.MoveTracks(playlist.Id, ["b", "c"], 1));
        Assert.False(service.MoveTracks(playlist.Id, ["a"], 0));
        Assert.False(service.MoveTracks(playlist.Id, [], -1));
        Assert.False(service.MoveTracks("missing", ["a"], -1));
        Assert.Equal(new[] { "a", "b", "c" }, service.GetById(playlist.Id)!.TrackIds);

        // 部分选中项到达边界：只有还能移动的选中项移动
        Assert.True(service.MoveTracks(playlist.Id, ["a", "c"], 1));
        Assert.Equal(new[] { "b", "a", "c" }, service.GetById(playlist.Id)!.TrackIds);
    }

    // ------------------------------------------------------------------ RemoveTracksFromAll

    [Fact]
    public void Playlist_RemoveTracksFromAll_Cleans_All_Playlists_And_Cover_References()
    {
        var service = new PlaylistService(_paths);
        var first = service.Create("一");
        service.AddTracks(first.Id, ["a", "b", "c"]);
        service.SetCoverFromTrack(first.Id, "b");
        var second = service.Create("二");
        service.AddTracks(second.Id, ["b", "d"]);
        service.SetCoverFromTrack(second.Id, "d");

        service.RemoveTracksFromAll(["b"]);

        Assert.Equal(new[] { "a", "c" }, service.GetById(first.Id)!.TrackIds);
        Assert.Equal(PlaylistCoverMode.None, service.GetById(first.Id)!.Cover.Mode);
        Assert.Equal(new[] { "d" }, service.GetById(second.Id)!.TrackIds);
        Assert.Equal(PlaylistCoverMode.Track, service.GetById(second.Id)!.Cover.Mode);
        Assert.Equal("d", service.GetById(second.Id)!.Cover.TrackId);

        service.RemoveTrackFromAll("d");
        Assert.Empty(service.GetById(second.Id)!.TrackIds);
        Assert.Equal(PlaylistCoverMode.None, service.GetById(second.Id)!.Cover.Mode);

        service.RemoveTracksFromAll([]);
        var reloaded = new PlaylistService(_paths);
        Assert.Equal(new[] { "a", "c" }, reloaded.GetById(first.Id)!.TrackIds);
        Assert.Empty(reloaded.GetById(second.Id)!.TrackIds);
    }

    // ------------------------------------------------------------------ LibraryService.RemoveMany

    [Fact]
    public void Library_RemoveMany_Removes_Tracks_Deletes_Covers_Raises_One_Change_And_Persists()
    {
        Track MakeTrack(string id, string? coverFile)
        {
            var track = new Track
            {
                Id = id,
                FilePath = Path.Combine(_tempRoot, id + ".mp3"),
                Title = "T-" + id,
            };
            if (coverFile != null)
            {
                var coverPath = Path.Combine(_tempRoot, coverFile);
                File.WriteAllBytes(coverPath, [1, 2, 3]);
                track.CoverPath = coverPath;
            }

            return track;
        }

        var first = MakeTrack("t1", "c1.png");
        var second = MakeTrack("t2", "c2.png");
        var third = MakeTrack("t3", null);
        JsonFile.Save(_paths.LibraryFile, new List<Track> { first, second, third });
        var library = new LibraryService(_paths, new MetadataService(_paths));
        var changeEvents = 0;
        library.Changed += (_, _) => changeEvents++;

        var removed = library.RemoveMany(["t1", "t3", "missing"]);

        Assert.Equal(2, removed);
        Assert.Equal(1, changeEvents);
        Assert.Equal(new[] { "t2" }, library.Tracks.Select(t => t.Id).ToArray());
        Assert.False(File.Exists(first.CoverPath));
        Assert.True(File.Exists(second.CoverPath));

        Assert.True(library.Remove("t2"));
        Assert.Equal(2, changeEvents);
        Assert.False(library.Remove("t2"));
        Assert.Equal(0, library.RemoveMany([]));
        Assert.Equal(0, library.RemoveMany(["not-exist"]));

        var reloaded = new LibraryService(_paths, new MetadataService(_paths));
        Assert.Empty(reloaded.Tracks);
    }
}
