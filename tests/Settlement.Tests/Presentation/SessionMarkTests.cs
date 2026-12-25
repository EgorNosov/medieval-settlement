using Settlement.Presentation.Interface;

namespace Settlement.Tests.Presentation;

public sealed class SessionMarkTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "settlement-mark-" + Path.GetRandomFileName());

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    private SessionMark Game(int process, params int[] running) => new(_folder, process, running.Contains);

    [Fact]
    public void Game_closed_properly_is_not_a_crash()
    {
        var first = Game(1);
        Assert.False(first.Begin());
        first.End();
        Assert.False(Game(2).Begin());
    }

    [Fact]
    public void Game_that_vanished_is_reported_once()
    {
        Game(1).Begin();
        var next = Game(2);
        Assert.True(next.Begin());
        next.End();
        Assert.False(Game(3).Begin());
    }

    [Fact]
    public void Number_of_the_process_used_again_does_not_hide_a_crash()
    {
        Game(1).Begin();
        Assert.True(Game(1, 1).Begin());
    }

    [Fact]
    public void Second_copy_neither_reports_nor_removes_the_mark_of_the_first()
    {
        Game(1).Begin();
        var second = Game(2, running: 1);
        Assert.False(second.Begin());
        second.End();
        Assert.True(Game(3).Begin());
    }

    [Fact]
    public void Last_log_is_the_newest_but_the_one_being_written()
    {
        Assert.Null(SessionMark.LastLog(_folder, "godot.log"));
        Directory.CreateDirectory(_folder);
        foreach (var (name, hour) in new[] { ("godot.log", 9), ("godot2026-01-02.log", 8), ("godot2026-01-01.log", 7) })
        {
            File.WriteAllText(Path.Combine(_folder, name), "");
            File.SetLastWriteTimeUtc(Path.Combine(_folder, name), new DateTime(2026, 1, 2, hour, 0, 0, DateTimeKind.Utc));
        }
        Assert.Equal("godot2026-01-02.log", Path.GetFileName(SessionMark.LastLog(_folder, "godot.log")));
    }
}
