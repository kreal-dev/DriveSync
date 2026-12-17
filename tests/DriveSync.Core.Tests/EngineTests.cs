using DriveSync.Core;

namespace DriveSync.Core.Tests;

/// <summary>The checks of the Mac version's --selftest, one test each, each on its own world.</summary>
public class EngineTests
{
    private static string[] TmpFiles(params string[] roots) =>
        // Links are not followed: the world has one to /tmp, whose system folders are not readable on Linux.
        roots.Where(Directory.Exists).SelectMany(r => Directory.EnumerateFiles(r, ".dsync-tmp-*",
            new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint })).ToArray();

    /// <summary>First pass, then: a.txt edited on the drive (newer), a file made elsewhere, and a Mac file older than the drive's.</summary>
    private static (string MacOld, string DriveNew, string Name) DriveChanged(World w)
    {
        w.Push();
        World.Put(w.Dst, "a.txt", "edited on the drive");
        World.SetMTime(w.Dst, "a.txt", World.MTime(w.Src, "a.txt") + 600);
        World.Put(w.Dst, "from-windows/w.txt", "made elsewhere");
        var name = "drivesync-test-" + Guid.NewGuid().ToString("N")[..8] + ".txt";
        World.Put(w.Src, name, "old on the Mac");
        World.SetMTime(w.Src, name, World.MTime(w.Src, "a.txt") - 600);
        World.Put(w.Dst, name, "new on the drive");
        return (Path.Combine(w.Src, name), Path.Combine(w.Dst, name), name);
    }

    [Fact]
    public void T01_first_pass_copies_the_3_real_files()
    {
        using var w = new World();
        var s = w.Push();
        Assert.Equal(3, s.Copied);
        Assert.Empty(s.Errors);
    }

    [Fact]
    public void T02_content_arrives_on_the_drive()
    {
        using var w = new World();
        w.Push();
        Assert.Equal("one", World.Get(w.Dst, "a.txt"));
    }

    [Fact]
    public void T03_a_new_subfolder_is_copied()
    {
        using var w = new World();
        w.Push();
        Assert.Equal("bee", World.Get(w.Dst, "sub/b.txt"));
    }

    [Fact]
    public void T04_unicode_names()
    {
        using var w = new World();
        w.Push();
        Assert.Equal("юникод", World.Get(w.Dst, "Фото альбом/ё.txt"));
    }

    [Fact]
    public void T05_ds_store_and_dot_underscore_files_are_not_copied()
    {
        using var w = new World();
        w.Push();
        Assert.False(World.Has(w.Dst, ".DS_Store"));
        Assert.False(World.Has(w.Dst, "._a.txt"));
    }

    [Fact]
    public void T06_excluded_names_and_star_suffix_are_skipped()
    {
        using var w = new World();
        w.Push();
        Assert.False(World.Has(w.Dst, "node_modules"));
        Assert.False(World.Has(w.Dst, "app.nosync"));
    }

    [Fact]
    public void T07_symlinks_are_skipped()
    {
        using var w = new World();
        if (!File.GetAttributes(Path.Combine(w.Src, "link")).HasFlag(FileAttributes.ReparsePoint)) return;  // links cannot be made here
        w.Push();
        Assert.False(World.Has(w.Dst, "link"));
    }

    [Fact]
    public void T08_files_only_on_the_drive_are_kept()
    {
        using var w = new World();
        w.Push();
        Assert.Equal("keep me", World.Get(w.Dst, "only-on-drive.txt"));
    }

    [Fact]
    public void T09_copy_keeps_the_modification_time()
    {
        using var w = new World();
        w.Push();
        Assert.True(Math.Abs(World.MTime(w.Dst, "a.txt") - World.MTime(w.Src, "a.txt")) <= 1);
    }

    [Fact]
    public void T10_second_pass_copies_nothing()
    {
        using var w = new World();
        w.Push();
        var s = w.Push();
        Assert.Equal(0, s.Copied);
        Assert.Equal(3, s.Unchanged);
    }

    [Fact]
    public void T11_changed_size_is_copied_again()
    {
        using var w = new World();
        w.Push();
        World.Put(w.Src, "a.txt", "one, longer");
        var s = w.Push();
        Assert.Equal(1, s.Copied);
        Assert.Equal("one, longer", World.Get(w.Dst, "a.txt"));
    }

    [Fact]
    public void T12_same_size_newer_time_is_copied_again()
    {
        using var w = new World();
        w.Push();
        World.Put(w.Src, "sub/b.txt", "BEE");
        World.SetMTime(w.Src, "sub/b.txt", World.MTime(w.Src, "sub/b.txt") + 100);
        var s = w.Push();
        Assert.Equal(1, s.Copied);
        Assert.Equal("BEE", World.Get(w.Dst, "sub/b.txt"));
    }

    private static World WatcherWorld()
    {
        var w = new World();
        w.Push();
        World.Put(w.Src, "sub/c.txt", "see");
        World.Put(w.Src, "fresh/deep/d.txt", "dee");
        return w;
    }

    [Fact]
    public void T13_one_level_an_existing_subfolder_waits_for_its_own_event()
    {
        using var w = WatcherWorld();
        w.Push(recursive: false);
        Assert.False(World.Has(w.Dst, "sub/c.txt"));
    }

    [Fact]
    public void T14_one_level_a_new_subfolder_is_copied_whole()
    {
        using var w = WatcherWorld();
        w.Push(recursive: false);
        Assert.Equal("dee", World.Get(w.Dst, "fresh/deep/d.txt"));
    }

    [Fact]
    public void T15_event_for_sub_copies_sub_c()
    {
        using var w = WatcherWorld();
        w.Push(recursive: false);
        var s = w.Push(recursive: false, relative: "sub");
        Assert.Equal(1, s.Copied);
        Assert.True(World.Has(w.Dst, "sub/c.txt"));
    }

    [Fact]
    public void T16_a_folder_deleted_before_its_event_is_not_an_error()
    {
        using var w = new World();
        w.Push();
        Assert.Empty(w.Push(recursive: false, relative: "gone/away").Errors);
    }

    [Fact]
    public void T17_stop_copies_nothing_more()
    {
        using var w = new World();
        w.Push();
        World.Put(w.Src, "e.txt", "eee");
        w.Engine.IsCancelled = () => true;
        var s = w.Push();
        Assert.True(s.Cancelled);
        Assert.Equal(0, s.Copied);
        Assert.False(World.Has(w.Dst, "e.txt"));
    }

    [Fact]
    public void T18_not_enough_space_is_an_error_and_nothing_is_copied()
    {
        using var w = new World();
        w.Push();
        World.Put(w.Src, "e.txt", "eee");
        w.Engine.ReserveBytes = long.MaxValue / 2;
        var s = w.Push();
        Assert.Equal(0, s.Copied);
        Assert.Single(s.Errors);
        Assert.StartsWith("Not enough space", s.Errors[0]);
    }

    [Fact]
    public void T19_a_newer_file_on_the_drive_is_never_overwritten()
    {
        using var w = new World();
        w.Push();
        World.Put(w.Dst, "a.txt", "edited on the drive");
        World.SetMTime(w.Dst, "a.txt", World.MTime(w.Src, "a.txt") + 600);
        var s = w.Push();
        Assert.Equal(1, s.TargetNewer);
        Assert.Equal("edited on the drive", World.Get(w.Dst, "a.txt"));
    }

    [Fact]
    public void T20_drive_check_lists_what_is_newer_or_only_on_the_drive()
    {
        using var w = new World();
        w.Push();
        World.Put(w.Dst, "a.txt", "edited on the drive");
        World.SetMTime(w.Dst, "a.txt", World.MTime(w.Src, "a.txt") + 600);
        World.Put(w.Dst, "from-windows/w.txt", "made elsewhere");
        var s = w.Back(dry: true).SyncSource(w.Dst, w.Src, "", true);
        Assert.Equal(0, s.Copied);
        Assert.Equal(3, s.PlannedCount);
        Assert.Equal(["a.txt", Path.Combine("from-windows", "w.txt"), "only-on-drive.txt"], s.PlannedPaths.Order(StringComparer.Ordinal));
        Assert.Equal(["a.txt", Path.Combine("from-windows", "w.txt"), "only-on-drive.txt"], s.PlannedItems.Select(i => i.Path).Order(StringComparer.Ordinal));
        Assert.True(s.PlannedItems.Single(i => i.Path == "a.txt").Newer);
        Assert.False(s.PlannedItems.Single(i => i.Path == "only-on-drive.txt").Newer);
    }

    [Fact]
    public void T21_the_check_copies_nothing()
    {
        using var w = new World();
        w.Push();
        World.Put(w.Dst, "from-windows/w.txt", "made elsewhere");
        w.Back(dry: true).SyncSource(w.Dst, w.Src, "", true);
        Assert.False(World.Has(w.Src, "from-windows"));
    }

    [Fact]
    public void T22_taking_from_the_drive_brings_the_newer_and_missing_files()
    {
        using var w = new World();
        var (macOld, _, name) = DriveChanged(w);
        var back = w.Back(dry: false);
        back.TrashReplaced = true;
        var s = back.SyncSource(w.Dst, w.Src, "", true);
        Assert.Equal(4, s.Copied);
        Assert.Equal("edited on the drive", World.Get(w.Src, "a.txt"));
        Assert.Equal("new on the drive", File.ReadAllText(macOld));
        Assert.Equal("made elsewhere", World.Get(w.Src, "from-windows/w.txt"));
        Assert.True(World.Has(w.Src, name));
    }

    [Fact]
    public void T23_the_old_versions_went_to_the_trash_and_only_ours_are_removed_from_it()
    {
        using var w = new World();
        var (_, _, name) = DriveChanged(w);
        var back = w.Back(dry: false);
        back.TrashReplaced = true;
        var s = back.SyncSource(w.Dst, w.Src, "", true);
        Assert.Equal(2, s.TrashedPaths.Count);
        if (OperatingSystem.IsWindows()) return;  // the Recycle Bin shows no path to look into
        var trashed = s.TrashedPaths.Single(t => Path.GetFileName(t).StartsWith("drivesync-test-"));
        Assert.Equal("old on the Mac", File.ReadAllText(trashed));
        Assert.True(File.Exists(Path.Combine(Trash.FreedesktopFolder(), "info", Path.GetFileName(trashed) + ".trashinfo")));
        Assert.StartsWith(w.Root, trashed);  // the freedesktop trash is pinned to the test's own folder
        foreach (var t in s.TrashedPaths) File.Delete(t);
        _ = name;
    }

    [Fact]
    public void T24_after_taking_the_drive_has_nothing_newer()
    {
        using var w = new World();
        DriveChanged(w);
        var back = w.Back(dry: false);
        back.TrashReplaced = true;
        back.SyncSource(w.Dst, w.Src, "", true);
        Assert.Equal(0, w.Back(dry: true).SyncSource(w.Dst, w.Src, "", true).PlannedCount);
    }

    [Fact]
    public void T25_and_nothing_goes_back_the_other_way()
    {
        using var w = new World();
        DriveChanged(w);
        var back = w.Back(dry: false);
        back.TrashReplaced = true;
        back.SyncSource(w.Dst, w.Src, "", true);
        var s = w.Push();
        Assert.Equal(0, s.Copied);
        Assert.Equal(0, s.TargetNewer);
    }

    [Fact]
    public void T26_a_drive_folder_inside_the_source_is_refused()
    {
        using var w = new World();
        w.Push();
        var inside = Path.Combine(w.Src, "backup");
        var s = w.Engine.SyncSource(w.Src, inside, "", true);
        Assert.Equal(0, s.Copied);
        Assert.Single(s.Errors);
        Assert.False(Directory.Exists(inside));
    }

    /// <summary>A copy that lost its time, a file older than exFAT can keep, and a real edit.</summary>
    private static void Times(World w)
    {
        World.Put(w.Src, "times/2013.jpg", "same bytes");
        World.Put(w.Dst, "times/2013.jpg", "same bytes");
        World.SetMTime(w.Src, "times/2013.jpg", 1376094728);
        World.SetMTime(w.Dst, "times/2013.jpg", 1797543241);
        World.Put(w.Src, "times/1970.jpg", "from 1970");
        World.Put(w.Dst, "times/1970.jpg", "from 1970");
        World.SetMTime(w.Src, "times/1970.jpg", 0);
        World.SetMTime(w.Dst, "times/1970.jpg", 315529200);  // 1 January 1980, local time in Europe
        World.Put(w.Src, "times/edited.txt", "version A");
        World.Put(w.Dst, "times/edited.txt", "version B");
        World.SetMTime(w.Src, "times/edited.txt", 1376094728);
        World.SetMTime(w.Dst, "times/edited.txt", 1797543241);
    }

    [Fact]
    public void T27_newer_on_drive_leaves_out_same_bytes_with_another_time_and_pre_1980_times()
    {
        using var w = new World(populate: false);
        Times(w);
        var s = w.Back(dry: true).SyncSource(Path.Combine(w.Dst, "times"), Path.Combine(w.Src, "times"), "", true);
        Assert.Equal(1, s.PlannedCount);
        Assert.Equal("edited.txt", s.PlannedPaths[0]);
    }

    [Fact]
    public void T28_a_copy_that_lost_its_time_gets_the_Mac_time_back_and_a_real_edit_stays()
    {
        using var w = new World(populate: false);
        Times(w);
        var fix = new Engine { ReserveBytes = 0, FixTargetTimes = true };
        var s = fix.SyncSource(Path.Combine(w.Src, "times"), Path.Combine(w.Dst, "times"), "", true);
        Assert.Equal(0, s.Copied);
        Assert.Equal(1, s.TimesFixed);
        Assert.Equal(1376094728, World.MTime(w.Dst, "times/2013.jpg"));
        Assert.Equal(1, s.TargetNewer);
        Assert.Equal("version B", World.Get(w.Dst, "times/edited.txt"));
    }

    [Fact]
    public void T29_no_temporary_files_are_left()
    {
        using var w = new World();
        DriveChanged(w);
        var back = w.Back(dry: false);
        back.TrashReplaced = true;
        back.SyncSource(w.Dst, w.Src, "", true);
        w.Push();
        Assert.Empty(TmpFiles(w.Dst, w.Src));
    }

    [Fact]
    public void T30_fix_source_times_gives_the_source_the_target_time_not_the_other_way()
    {
        using var w = new World(populate: false);
        Times(w);
        // the drive is the source here, as in the pull pass: it takes the Mac's time
        var drivePass = new Engine { ReserveBytes = 0, SourceWinsTies = false, FixSourceTimes = true };
        var s = drivePass.SyncSource(Path.Combine(w.Dst, "times"), Path.Combine(w.Src, "times"), "", true);
        Assert.Equal(1, s.TimesFixed);
        Assert.Equal(1376094728, World.MTime(w.Dst, "times/2013.jpg"));
        Assert.Equal(1376094728, World.MTime(w.Src, "times/2013.jpg"));
        // and with FixTargetTimes on the same direction it is the Mac that takes the drive's time
        using var v = new World(populate: false);
        Times(v);
        var other = new Engine { ReserveBytes = 0, SourceWinsTies = false, FixTargetTimes = true };
        other.SyncSource(Path.Combine(v.Dst, "times"), Path.Combine(v.Src, "times"), "", true);
        Assert.Equal(1797543241, World.MTime(v.Src, "times/2013.jpg"));
        Assert.Equal(1797543241, World.MTime(v.Dst, "times/2013.jpg"));
    }

    [Fact]
    public void T31_a_dry_run_changes_nothing_not_even_times()
    {
        using var w = new World(populate: false);
        Times(w);
        var dry = new Engine { ReserveBytes = 0, DryRun = true, FixTargetTimes = true };
        var s = dry.SyncSource(Path.Combine(w.Src, "times"), Path.Combine(w.Dst, "times"), "", true);
        Assert.Equal(0, s.TimesFixed);
        Assert.Equal(1797543241, World.MTime(w.Dst, "times/2013.jpg"));
    }

    [Fact]
    public void T32_the_engine_never_deletes_on_the_target()
    {
        using var w = new World();
        World.Put(w.Dst, "extra/deep/x.txt", "mine");
        w.Push();
        w.Push();
        Assert.Equal("mine", World.Get(w.Dst, "extra/deep/x.txt"));
        Assert.Equal("keep me", World.Get(w.Dst, "only-on-drive.txt"));
    }

    [Fact]
    public void T33_plan_keeps_the_first_200_with_size_and_kind()
    {
        using var w = new World(populate: false);
        for (var i = 0; i < 230; i++) World.Put(w.Src, $"f{i:D3}.txt", new string('x', i + 1));
        var s = new Engine { ReserveBytes = 0, DryRun = true }.SyncSource(w.Src, w.Dst, "", true);
        Assert.Equal(230, s.PlannedCount);
        Assert.Equal(200, s.PlannedItems.Count);
        Assert.Equal(200, s.PlannedPaths.Count);
        Assert.Equal(new DriveItem("f000.txt", 1, false), s.PlannedItems[0]);
        Assert.Equal(Enumerable.Range(1, 230).Sum(), s.PlannedBytes);
    }

    [Fact]
    public void T34_a_folder_where_a_file_should_be_is_an_error_not_a_replacement()
    {
        using var w = new World(populate: false);
        World.Put(w.Src, "x", "file");
        Directory.CreateDirectory(Path.Combine(w.Dst, "x"));
        var s = w.Push();
        Assert.Equal(0, s.Copied);
        Assert.Single(s.Errors);
        Assert.True(Directory.Exists(Path.Combine(w.Dst, "x")));
    }

    [Fact]
    public void T35_comparable_has_the_1980_floor()
    {
        Assert.Equal(315619200, Engine.Comparable(0));
        Assert.Equal(315619200, Engine.Comparable(315529200));
        Assert.Equal(1376094728, Engine.Comparable(1376094728));
    }

    [Fact]
    public void T36_progress_reports_the_plan_and_ends_with_an_empty_file()
    {
        using var w = new World();
        var calls = new List<(string, long, long)>();
        w.Engine.Progress = (f, d, t) => calls.Add((f, d, t));
        w.Push();
        Assert.NotEmpty(calls);
        Assert.Equal("", calls[^1].Item1);
        Assert.Equal(calls[^1].Item3, calls[^1].Item2);
    }

    // ───────────── settings ─────────────

    private static string[] HomeFor(World w, out string home)
    {
        home = Path.Combine(w.Root, "home");
        var offered = new[] { "Downloads", "Documents", "video edit" };
        string[] never = OperatingSystem.IsWindows() ? ["AppData", "Favorites", "OneDrive - Work"] :
            OperatingSystem.IsMacOS() ? ["Library", "Applications", "Public", ".hidden"] : ["snap", ".hidden"];
        foreach (var d in offered.Concat(never)) Directory.CreateDirectory(Path.Combine(home, d));
        try { Directory.CreateSymbolicLink(Path.Combine(home, "linked"), Path.GetTempPath()); } catch { /* no links here */ }
        File.WriteAllText(Path.Combine(home, "file.txt"), "x");
        return never;
    }

    [Fact]
    public void T37_home_folders_without_system_folders_hidden_links_and_files()
    {
        using var w = new World();
        HomeFor(w, out var home);
        var settings = Settings.Load();
        settings.MergeHomeFolders(home);
        Assert.Equal(["Documents", "Downloads", "video edit"], settings.Folders.Select(f => f.Name));
    }

    [Fact]
    public void T38_ticks_and_destination_are_remembered()
    {
        using var w = new World();
        HomeFor(w, out var home);
        var settings = Settings.Load();
        settings.MergeHomeFolders(home);
        settings.Folders[1].Enabled = true;
        settings.DestinationRoot = Path.Combine(w.Root, "Drive");
        Directory.CreateDirectory(settings.DestinationRoot);
        settings.Save();
        var again = Settings.Load();
        again.MergeHomeFolders(home);
        Assert.Equal(3, again.Folders.Count);
        Assert.False(again.Folders[0].Enabled);
        Assert.True(again.Folders[1].Enabled);
        Assert.Equal(settings.DestinationRoot, again.DestinationRoot);
    }

    [Fact]
    public void T39_a_folder_lands_under_the_drive_root_with_its_own_name()
    {
        using var w = new World();
        HomeFor(w, out var home);
        var settings = new Settings { DestinationRoot = Path.Combine(w.Root, "Drive") };
        settings.MergeHomeFolders(home);
        Assert.Equal(Path.Combine(w.Root, "Drive", "video edit"), settings.DestinationFor(settings.Folders[2]));
    }

    [Fact]
    public void T40_an_existing_root_counts_as_connected()
    {
        using var w = new World();
        var settings = new Settings { DestinationRoot = Path.Combine(w.Root, "Plugged") };
        Assert.False(settings.DestinationAvailable);
        Directory.CreateDirectory(settings.DestinationRoot);
        Assert.True(settings.DestinationAvailable);
    }

    [Fact]
    public void T41_a_missing_root_counts_as_not_connected()
    {
        var settings = new Settings { DestinationRoot = Path.Combine(Path.GetTempPath(), "drivesync-no-such-drive-" + Guid.NewGuid().ToString("N")) };
        Assert.False(settings.DestinationAvailable);
        Assert.False(new Settings().DestinationAvailable);
    }
}
