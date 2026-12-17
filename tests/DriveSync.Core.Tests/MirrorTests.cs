using System.Text.Json;
using DriveSync.Core;

namespace DriveSync.Core.Tests;

/// <summary>The mirror, exact copies, a folder's own place, other source folders, export and import: the cases of the Mac self-test.</summary>
public class MirrorEngineTests
{
    private static string[] List(string root) =>
        Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(root, p).Replace('\\', '/'))
            .Where(p => !Path.GetFileName(p).StartsWith("._", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal).ToArray();

    /// <summary>The Mac self-test's folder pair: a drive copy with a newer other version, a stray file and a stray folder (with an AppleDouble file in it).</summary>
    private static (string Src, string Dst) PhotoOrganizer(World w)
    {
        var src = Path.Combine(w.Root, "Mac", "PhotoOrganizer");
        var dst = Path.Combine(w.Root, "Drive", "AppData", "Roaming", "Photo Organizer");
        World.Put(src, "library.db", "new database");
        World.Put(src, "thumbs/1.jpg", "thumb");
        World.Put(dst, "library.db", "old database, other");
        World.SetMTime(dst, "library.db", World.MTime(src, "library.db") + 3600);
        World.Put(dst, "stale.log", "from before");
        World.Put(dst, "old cache/x.bin", "x");
        World.Put(dst, "old cache/y.bin", "y");
        World.Put(dst, "old cache/._x.bin", "apple double");
        World.Put(dst, "._stale.log", "apple double");
        return (src, dst);
    }

    private static Engine Mirror(bool dry) => new() { ReserveBytes = 0, Mirror = true, TrashReplaced = true, DryRun = dry };

    [Fact]
    public void Mirror_preview_counts_extras_and_replacements_and_touches_nothing()
    {
        using var w = new World(populate: false);
        var (src, dst) = PhotoOrganizer(w);
        var before = List(dst);
        var s = Mirror(dry: true).SyncSource(src, dst, "", true);
        Assert.Equal(3, s.ExtraCount);   // stale.log, x.bin, y.bin: no AppleDouble file
        Assert.Equal(11 + 1 + 1, s.ExtraBytes);  // "from before" is 11 bytes
        Assert.Equivalent(new[] { "stale.log", "old cache/" }, s.ExtraPaths);
        Assert.Equal(1, s.ReplacedCount);
        Assert.Equal(2, s.PlannedCount);
        Assert.Empty(s.TrashedPaths);
        Assert.Equal("from before", World.Get(dst, "stale.log"));
        Assert.Equal("old database, other", World.Get(dst, "library.db"));
        Assert.Equal(before, List(dst));
        Assert.False(World.Has(dst, "thumbs"));
    }

    [Fact]
    public void Mirror_pass_leaves_exactly_the_sources_files_and_the_rest_in_the_trash()
    {
        using var w = new World(populate: false);
        var (src, dst) = PhotoOrganizer(w);
        var s = Mirror(dry: false).SyncSource(src, dst, "", true);
        Assert.Equal(["library.db", "thumbs", "thumbs/1.jpg"], List(dst));
        Assert.Equal("new database", World.Get(dst, "library.db"));
        Assert.Equal(3, s.TrashedPaths.Count);  // the replaced database, the stray file, the stray folder
        Assert.Empty(s.Errors);
        if (OperatingSystem.IsWindows()) return;  // the Recycle Bin shows no path to look into
        Assert.Contains(s.TrashedPaths, t => File.Exists(t) && File.ReadAllText(t) == "old database, other");
        Assert.Contains(s.TrashedPaths, t => Directory.Exists(t) && File.Exists(Path.Combine(t, "y.bin")));
        Assert.All(s.TrashedPaths, t => Assert.StartsWith(w.Root, t));  // the pinned trash: only the test's own files
    }

    [Fact]
    public void Mirror_without_a_trash_for_replaced_still_removes_extras_into_the_trash_and_keeps_nothing_newer()
    {
        using var w = new World(populate: false);
        var (src, dst) = PhotoOrganizer(w);
        var engine = new Engine { ReserveBytes = 0, Mirror = true };
        var s = engine.SyncSource(src, dst, "", true);
        Assert.Equal("new database", World.Get(dst, "library.db"));  // the source wins even over a newer target
        Assert.Equal(0, s.TargetNewer);
        Assert.Equal(2, s.TrashedPaths.Count);  // extras only: the replaced file was not asked to be kept
    }

    [Fact]
    public void Mirror_of_one_level_removes_a_folder_deleted_in_the_source()
    {
        using var w = new World(populate: false);
        var (src, dst) = PhotoOrganizer(w);
        Mirror(dry: false).SyncSource(src, dst, "", true);
        World.Put(src, "later.txt", "later");
        Directory.Delete(Path.Combine(src, "thumbs"), true);
        var s = Mirror(dry: false).SyncSource(src, dst, "", false);
        Assert.True(World.Has(dst, "later.txt"));
        Assert.False(World.Has(dst, "thumbs"));
        Assert.Single(s.TrashedPaths);
    }

    [Fact]
    public void Mirror_of_one_level_does_not_look_deeper_than_one_level()
    {
        using var w = new World(populate: false);
        World.Put(w.Src, "sub/a.txt", "a");
        World.Put(w.Dst, "sub/a.txt", "a");
        World.Put(w.Dst, "sub/deeper-extra.txt", "x");
        var s = Mirror(dry: false).SyncSource(w.Src, w.Dst, "", false);
        Assert.Empty(s.TrashedPaths);
        Assert.True(World.Has(w.Dst, "sub/deeper-extra.txt"));
        s = Mirror(dry: false).SyncSource(w.Src, w.Dst, "", true);
        Assert.Single(s.TrashedPaths);
        Assert.False(World.Has(w.Dst, "sub/deeper-extra.txt"));
    }

    [Fact]
    public void Mirror_never_counts_or_trashes_excluded_names()
    {
        using var w = new World(populate: false);
        World.Put(w.Src, "a.txt", "a");
        World.Put(w.Dst, "a.txt", "a");
        World.Put(w.Dst, "._a.txt", "x");
        World.Put(w.Dst, ".DS_Store", "x");
        World.Put(w.Dst, "node_modules/p.js", "x");
        World.Put(w.Dst, "gone/._y", "x");
        World.Put(w.Dst, "gone/z.txt", "z");
        var engine = new Engine { ReserveBytes = 0, Mirror = true, DryRun = true, Excluded = ["node_modules"] };
        var s = engine.SyncSource(w.Src, w.Dst, "", true);
        Assert.Equal(1, s.ExtraCount);
        Assert.Equal(["gone/"], s.ExtraPaths);
        engine.DryRun = false;
        s = engine.SyncSource(w.Src, w.Dst, "", true);
        Assert.Single(s.TrashedPaths);
        Assert.True(World.Has(w.Dst, "._a.txt") && World.Has(w.Dst, ".DS_Store") && World.Has(w.Dst, "node_modules/p.js"));
    }

    [Fact]
    public void Compare_flags_say_which_side_is_newer_and_how_big_the_other_copy_is()
    {
        using var w = new World(populate: false);
        var mac = Path.Combine(w.Root, "Mac", "Exact");
        var drive = Path.Combine(w.Root, "Drive", "Exact");
        World.Put(mac, "only-mac.txt", "mac");
        World.Put(mac, "both.txt", "mac version, longer");
        World.Put(drive, "both.txt", "drive version");
        World.SetMTime(drive, "both.txt", World.MTime(mac, "both.txt") + 3600);
        World.Put(drive, "only-drive/x.txt", "drive");
        var s = new Engine { ReserveBytes = 0, Mirror = true, DryRun = true }.SyncSource(mac, drive, "", true);
        var both = s.PlannedItems.Single(i => i.Path == "both.txt");
        var only = s.PlannedItems.Single(i => i.Path == "only-mac.txt");
        Assert.Equal(2, s.PlannedCount);
        Assert.Equal(1, s.ReplacedCount);
        Assert.Equal(1, s.ExtraCount);
        Assert.True(both.Newer && both.TargetNewer);
        Assert.Equal(13, both.TargetSize);
        Assert.False(only.Newer || only.TargetNewer);
        Assert.Equal(0, only.TargetSize);
        Assert.Equal("drive version", World.Get(drive, "both.txt"));  // nothing changed
    }

    [Fact]
    public void Exact_copy_from_the_drive_makes_this_computers_folder_the_drives()
    {
        using var w = new World(populate: false);
        var mac = Path.Combine(w.Root, "Mac", "Exact");
        var drive = Path.Combine(w.Root, "Drive", "Exact");
        World.Put(mac, "only-mac.txt", "mac");
        World.Put(mac, "both.txt", "mac version, longer");
        World.Put(drive, "both.txt", "drive version");
        World.SetMTime(drive, "both.txt", World.MTime(mac, "both.txt") + 3600);
        World.Put(drive, "only-drive/x.txt", "drive");
        var exact = new Engine { ReserveBytes = 0, Mirror = true, TrashReplaced = true, SourceWinsTies = false };
        var s = exact.SyncSource(drive, mac, "", true);
        Assert.Equal(["both.txt", "only-drive", "only-drive/x.txt"], List(mac));
        Assert.Equal("drive version", World.Get(mac, "both.txt"));
        Assert.Equal(2, s.TrashedPaths.Count);
        // The check that follows has mirror off, as the model runs it: nothing newer on the drive, nothing to take.
        var check = new Engine { ReserveBytes = 0, SourceWinsTies = false, DryRun = true }.SyncSource(drive, mac, "", true);
        Assert.Equal(0, check.PlannedCount);
    }

    [Fact]
    public void A_folders_own_place_is_under_the_drives_root()
    {
        var settings = new Settings { DestinationRoot = Path.Combine("x", "Drive") };
        var own = new Folder { Path = Path.Combine("home", "Photo Organizer"), Destination = "AppData/Roaming/Photo Organizer", Mirror = true };
        var plain = new Folder { Path = Path.Combine("home", "Documents") };
        Assert.Equal(Path.Combine("x", "Drive", "AppData", "Roaming", "Photo Organizer"), settings.DestinationFor(own));
        Assert.Equal(Path.Combine("x", "Drive", "Documents"), settings.DestinationFor(plain));
    }
}

public class SettingsFileTests
{
    private static Settings Sample(out Folder own)
    {
        var settings = new Settings { DestinationRoot = "/Volumes/Backup/Mine", AutoSync = false, Theme = "light" };
        own = new Folder
        {
            Path = Path.Combine(Platform.HomeFolder, "Library", "Application Support", "Photo Organizer"),
            Custom = true, Enabled = true, Mirror = true, Destination = "AppData/Roaming/Photo Organizer",
            LastSync = DateTime.UtcNow, LastCopied = 7, LastErrors = 1, DriveNewerCount = 2, DriveNewerBytes = 9,
            DriveNewerItems = [new DriveItem("a.txt", 9, true)], LastErrorList = ["boom"],
        };
        settings.Folders.Add(own);
        settings.Folders.Add(new Folder { Path = "/elsewhere/Data" });
        settings.RememberDrive("/Volumes/Backup/Mine");
        return settings;
    }

    [Fact]
    public void Export_writes_home_paths_as_tilde_and_no_results_of_passes()
    {
        using var w = new World(populate: false);
        Sample(out _).Export(Path.Combine(w.Root, "export.json"));
        var text = File.ReadAllText(Path.Combine(w.Root, "export.json"));
        Assert.Contains("\"~/Library/Application Support/Photo Organizer\"", text);
        Assert.Contains("\"/elsewhere/Data\"", text);
        Assert.DoesNotContain("lastSync", text);
        Assert.DoesNotContain("lastCopied", text);
        Assert.DoesNotContain("driveNewer", text);
        Assert.DoesNotContain("lastError", text);
        Assert.DoesNotContain(Platform.HomeFolder.Replace("\\", "\\\\"), text);  // no absolute home path
        using var doc = JsonDocument.Parse(text);
        Assert.Equal("DriveSync", doc.RootElement.GetProperty("app").GetString());
        var folder = doc.RootElement.GetProperty("folders")[0];
        Assert.True(folder.GetProperty("mirror").GetBoolean());
        Assert.Equal("AppData/Roaming/Photo Organizer", folder.GetProperty("destination").GetString());
        Assert.Equal("/Volumes/Backup/Mine", doc.RootElement.GetProperty("knownDrives")[0].GetString());
    }

    [Fact]
    public void Import_brings_folders_back_with_their_places_and_modes()
    {
        using var w = new World(populate: false);
        var file = Path.Combine(w.Root, "export.json");
        var settings = Sample(out var own);
        settings.SourceRoot = Path.Combine(Platform.HomeFolder, "Work");
        settings.Export(file);
        var back = Settings.Import(file);
        var came = back.Folders.Single(f => f.Path == own.Path);  // "~/" expanded to this user's home
        Assert.True(came.Mirror && came.Enabled && came.Custom);
        Assert.Equal("AppData/Roaming/Photo Organizer", came.Destination);
        Assert.Equal(settings.Folders.Count, back.Folders.Count);
        Assert.Equal(settings.DestinationRoot, back.DestinationRoot);
        Assert.False(back.AutoSync);
        Assert.Equal("light", back.Theme);
        Assert.Equal(settings.SourceRoot, back.SourceRoot);
        Assert.Equal(settings.KnownDrives, back.KnownDrives);
        Assert.Null(came.LastSync);  // results of passes do not travel
    }

    [Fact]
    public void Import_expands_the_tilde_into_this_users_home()
    {
        using var w = new World(populate: false);
        var file = Path.Combine(w.Root, "other-computer.json");
        File.WriteAllText(file, """{"app":"DriveSync","folders":[{"path":"~/Pictures","enabled":true},{"path":"~"}],"sourceRoot":"~/Work"}""");
        var s = Settings.Import(file);
        Assert.Equal(Path.Combine(Platform.HomeFolder, "Pictures"), s.Folders[0].Path);
        Assert.Equal(Platform.HomeFolder, s.Folders[1].Path);
        Assert.Equal(Path.Combine(Platform.HomeFolder, "Work"), s.SourceRoot);
    }

    [Fact]
    public void A_file_that_is_not_settings_is_refused_with_the_message_key()
    {
        using var w = new World(populate: false);
        var file = Path.Combine(w.Root, "not-settings.json");
        File.WriteAllText(file, "{\"hello\": 1}");
        var e = Assert.Throws<InvalidDataException>(() => Settings.Import(file));
        Assert.Equal("Это не файл настроек DriveSync", e.Message);
        Assert.Equal("This is not a DriveSync settings file", Loc.L(e.Message));
        File.WriteAllText(file, "{\"folders\": 3}");
        Assert.Throws<InvalidDataException>(() => Settings.Import(file));
        File.WriteAllText(file, "not json at all");
        Assert.Throws<InvalidDataException>(() => Settings.Import(file));
    }

    [Fact]
    public void Saved_settings_keep_the_results_and_the_new_fields()
    {
        using var w = new World(populate: false);
        var settings = Sample(out var own);
        settings.SaveTo(Path.Combine(w.Root, "s.json"));
        var back = Settings.LoadFrom(Path.Combine(w.Root, "s.json"));
        var came = back.Folders[0];
        Assert.Equal(own.Path, came.Path);
        Assert.True(came.Mirror);
        Assert.Equal("AppData/Roaming/Photo Organizer", came.Destination);
        Assert.Equal(7, came.LastCopied);
        Assert.NotNull(came.LastSync);
        Assert.Equal(["/Volumes/Backup/Mine"], back.KnownDrives);
    }

    [Fact]
    public void Known_drives_are_newest_first_without_repeats_and_at_most_eight()
    {
        var s = new Settings();
        for (var i = 1; i <= 10; i++) s.RememberDrive("/Volumes/D" + i);
        s.RememberDrive("/Volumes/D5");
        s.RememberDrive("");
        Assert.Equal(8, s.KnownDrives.Count);
        Assert.Equal("/Volumes/D5", s.KnownDrives[0]);
        Assert.Equal("/Volumes/D10", s.KnownDrives[1]);
        Assert.Single(s.KnownDrives, "/Volumes/D5");
        Assert.DoesNotContain("/Volumes/D1", s.KnownDrives);
    }

    private static (Settings S, string Home, string Other) SourceRoots(World w)
    {
        var home = Path.Combine(w.Root, "home");
        var other = Path.Combine(w.Root, "other");
        foreach (var n in new[] { "Documents", "Downloads", "Music" }) Directory.CreateDirectory(Path.Combine(home, n));
        Directory.CreateDirectory(Path.Combine(other, "Projects"));
        var s = new Settings { SourceRoot = home };
        s.MergeHomeFolders(home);
        return (s, home, other);
    }

    [Fact]
    public void Another_source_folder_unticked_suggestions_leave_ticked_ones_stay()
    {
        using var w = new World(populate: false);
        var (s, _, other) = SourceRoots(w);
        s.Folders.Single(f => f.Name == "Downloads").Enabled = true;
        s.ChangeSourceRoot(other);
        s.MergeHomeFolders(other);
        var names = s.Folders.Select(f => f.Name).ToList();
        Assert.DoesNotContain("Documents", names);
        Assert.DoesNotContain("Music", names);
        Assert.Contains("Projects", names);
        Assert.True(s.Folders.Single(f => f.Name == "Downloads").Custom);
        Assert.Equal(other, s.EffectiveSourceRoot);
    }

    [Fact]
    public void Another_source_folder_compares_paths_after_links_are_resolved()
    {
        using var w = new World(populate: false);
        var (s, home, other) = SourceRoots(w);
        var link = Path.Combine(w.Root, "home-link");
        try { Directory.CreateSymbolicLink(link, home); } catch { return; }  // no right to make links here
        s.SourceRoot = link;  // the old folder is named through a link, the folders by their real path
        s.Folders.Single(f => f.Name == "Downloads").Enabled = true;
        s.ChangeSourceRoot(other);
        Assert.Equal(["Downloads"], s.Folders.Select(f => f.Name));
        Assert.True(s.Folders[0].Custom);
        Assert.Equal(Platform.Canonical(home), Platform.Canonical(link));
    }

    [Fact]
    public void Going_back_to_the_home_folder_clears_the_source_root()
    {
        using var w = new World(populate: false);
        var s = new Settings { SourceRoot = Path.Combine(w.Root, "other") };
        s.ChangeSourceRoot(SyncModel.HomeFolder);
        Assert.Equal("", s.SourceRoot);
        Assert.Equal(SyncModel.HomeFolder, s.EffectiveSourceRoot);
    }

    [Fact]
    public void Merge_still_skips_system_folders()
    {
        using var w = new World(populate: false);
        var home = Path.Combine(w.Root, "h");
        foreach (var n in new[] { "Documents", ".hidden", "Library", "Applications", "AppData" }) Directory.CreateDirectory(Path.Combine(home, n));
        var s = new Settings();
        s.MergeHomeFolders(home);
        // Hidden folders are skipped everywhere; the system folders by name only where the system has them.
        var names = s.Folders.Select(f => f.Name).ToList();
        Assert.Contains("Documents", names);
        Assert.DoesNotContain(".hidden", names);
        foreach (var system in names.Where(n => n != "Documents"))
            Assert.False(OperatingSystem.IsMacOS() && system is "Library" or "Applications", $"{system} offered on macOS");
        if (OperatingSystem.IsWindows()) Assert.DoesNotContain("AppData", names);
    }
}

public class MirrorModelTests
{
    private static (SyncModel Model, Folder Folder) Make(World w, bool enabled = true, bool autoSync = true)
    {
        var settings = new Settings { DestinationRoot = Path.Combine(w.Root, "Drive"), AutoSync = autoSync, Ready = true, Excluded = ["node_modules", "*.nosync"] };
        var folder = new Folder { Path = w.Src, Enabled = enabled };
        settings.Folders.Add(folder);
        return (new SyncModel(settings) { SettleDelay = TimeSpan.FromMilliseconds(150) }, folder);
    }

    [Fact]
    public async Task Turning_mirror_on_logs_it_and_the_pass_trashes_what_the_source_lacks()
    {
        using var w = new World();
        var (model, folder) = Make(w);
        using var _m = model;
        model.SetFolderMirror(folder, true);
        Assert.True(await model.WaitIdleAsync(TimeSpan.FromSeconds(15)));
        Assert.True(folder.Mirror);
        Assert.False(World.Has(w.Dst, "only-on-drive.txt"));
        Assert.Equal("one", World.Get(w.Dst, "a.txt"));
        var here = SyncModel.VolumeName(w.Src);
        var there = model.DriveVolume;   // both sides on one volume here: the drive side is named by its folder
        Assert.Contains(model.Log, l => l.Text == $"Downloads: mirror {here} → {there} is on");
        Assert.Contains(model.Log, l => l.Text == $"Downloads: mirror — moved to the Trash on {there}: 1");
        Assert.Equal(0, folder.DriveNewerCount);
        Assert.Contains("\"mirror\": true", File.ReadAllText(Settings.FilePath));
    }

    [Fact]
    public async Task A_mirror_folder_has_nothing_newer_on_the_drive()
    {
        using var w = new World();
        var (model, folder) = Make(w);
        using var _m = model;
        model.SyncAll();
        Assert.True(await model.WaitIdleAsync(TimeSpan.FromSeconds(15)));
        World.Put(w.Dst, "a.txt", "edited on the drive, longer");
        World.SetMTime(w.Dst, "a.txt", World.MTime(w.Src, "a.txt") + 3600);
        folder.DriveNewerCount = 5;
        folder.Mirror = true;
        model.SyncAll();
        Assert.True(await model.WaitIdleAsync(TimeSpan.FromSeconds(15)));
        Assert.Equal("one", World.Get(w.Dst, "a.txt"));
        Assert.Equal(0, folder.DriveNewerCount);
        Assert.Empty(folder.DriveNewerItems);
    }

    [Fact]
    public async Task Make_exact_from_this_computer_trashes_the_drives_extras_and_logs_it()
    {
        using var w = new World();
        var (model, folder) = Make(w);
        using var _m = model;
        model.MakeExact(folder, fromDrive: false);
        Assert.True(await model.WaitIdleAsync(TimeSpan.FromSeconds(15)));
        Assert.False(World.Has(w.Dst, "only-on-drive.txt"));
        Assert.Equal("one", World.Get(w.Dst, "a.txt"));
        Assert.False(folder.Mirror);
        var here = SyncModel.VolumeName(w.Src);
        var there = model.DriveVolume;   // both sides on one volume here: the drive side is named by its folder
        Assert.Contains(model.Log, l => l.Level == 1 && l.Text == $"Downloads: {there} is now an exact copy of {here} — 3 copied, 1 moved to the Trash");
    }

    [Fact]
    public async Task Make_exact_from_the_drive_makes_this_computers_folder_like_the_drive_and_leaves_nothing_newer()
    {
        using var w = new World();
        var (model, folder) = Make(w);
        using var _m = model;
        model.SyncAll();
        Assert.True(await model.WaitIdleAsync(TimeSpan.FromSeconds(15)));
        World.Put(w.Dst, "a.txt", "edited on the drive");
        World.SetMTime(w.Dst, "a.txt", World.MTime(w.Src, "a.txt") + 3600);
        World.Put(w.Src, "extra-on-this-computer.txt", "x");
        model.MakeExact(folder, fromDrive: true);
        Assert.True(await model.WaitIdleAsync(TimeSpan.FromSeconds(15)));
        Assert.Equal("edited on the drive", World.Get(w.Src, "a.txt"));
        Assert.False(World.Has(w.Src, "extra-on-this-computer.txt"));
        Assert.True(World.Has(w.Dst, "only-on-drive.txt") && World.Has(w.Src, "only-on-drive.txt"));
        Assert.False(folder.Mirror);
        Assert.Equal(0, folder.DriveNewerCount);
        var here = SyncModel.VolumeName(w.Src);
        var there = model.DriveVolume;   // both sides on one volume here: the drive side is named by its folder
        // The count of what went to the Trash is the system's business (the Recycle Bin counts differently).
        Assert.True(model.Log.Any(l => l.Text.StartsWith($"Downloads: {here} is now an exact copy of {there} — ") && l.Text.EndsWith("moved to the Trash")),
            "Log:\n" + string.Join("\n", model.Log.Select(l => l.Text)));
    }

    private static bool Wait(Func<bool> done, int seconds = 15)
    {
        // A file being replaced can be missing or locked for a moment (Windows): that is "not yet", not a failure.
        bool Done() { try { return done(); } catch (IOException) { return false; } catch (UnauthorizedAccessException) { return false; } }
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < end && !Done()) Thread.Sleep(30);
        return Done();
    }

    [Fact]
    public async Task A_mirror_from_the_drive_makes_this_computers_folder_like_the_drive_and_leaves_the_drive_alone()
    {
        using var w = new World();
        var (model, folder) = Make(w);
        using var _m = model;
        World.SetMTime(w.Dst, "only-on-drive.txt", 1_700_000_000);
        model.SetFolderMirror(folder, true, fromDrive: true);
        Assert.True(await model.WaitIdleAsync(TimeSpan.FromSeconds(15)));
        var here = SyncModel.VolumeName(w.Src);
        var there = model.DriveVolume;   // both sides on one volume here: the drive side is named by its folder
        Assert.True(folder.Mirror && folder.MirrorFromDrive);
        Assert.Equal("keep me", World.Get(w.Src, "only-on-drive.txt"));
        Assert.Equal(1_700_000_000, World.MTime(w.Src, "only-on-drive.txt"));   // the drive is the original: the copy takes its time
        Assert.False(World.Has(w.Src, "a.txt"));                                  // what the drive lacks went to the Trash
        Assert.False(World.Has(w.Src, "sub/b.txt"));
        Assert.False(World.Has(w.Dst, "a.txt"));                                  // nothing went to the drive
        Assert.Equal(1_700_000_000, World.MTime(w.Dst, "only-on-drive.txt"));
        Assert.Equal(0, folder.DriveNewerCount);
        Assert.Contains(model.Log, l => l.Text == $"Downloads: mirror {there} → {here} is on");
        Assert.Contains(model.Log, l => l.Text.StartsWith($"Downloads: {there} → {here} — 1 copied (7 B), ") && l.Level == 1);
        Assert.Contains("\"mirrorFrom\": \"drive\"", File.ReadAllText(Settings.FilePath));
        // keeping the direction when only the switch is flipped
        model.SetFolderMirror(folder, false);
        Assert.False(folder.MirrorFromDrive);
    }

    private static string? TryGet(string root, string rel)
    {
        try { return World.Get(root, rel); } catch (IOException) { return null; }
    }

    [Fact]
    public async Task A_change_made_on_the_drive_reaches_this_computer_while_running()
    {
        using var w = new World();
        var (model, folder) = Make(w);
        using var _m = model;
        folder.Mirror = true;
        folder.MirrorFromDrive = true;
        model.Start();
        Assert.True(await model.WaitIdleAsync(TimeSpan.FromSeconds(15)));
        Assert.False(World.Has(w.Src, "a.txt"));
        Thread.Sleep(300);
        World.Put(w.Dst, "made-on-drive.txt", "from the drive");
        Assert.True(Wait(() => World.Has(w.Src, "made-on-drive.txt") && TryGet(w.Src, "made-on-drive.txt") == "from the drive"));
        World.Put(w.Dst, "only-on-drive.txt", "edited on the drive");
        // On Windows the old version goes to the Recycle Bin a moment before the new one is renamed in: "not there yet" means wait.
        Assert.True(Wait(() => World.Has(w.Src, "only-on-drive.txt") && TryGet(w.Src, "only-on-drive.txt") == "edited on the drive"));
        // this computer's folder is not the one watched: a file made there is not copied to the drive
        World.Put(w.Src, "made-here.txt", "x");
        Thread.Sleep(800);
        Assert.False(World.Has(w.Dst, "made-here.txt"));
    }

    [Fact]
    public void The_direction_survives_saving_exporting_and_importing()
    {
        using var w = new World(populate: false);
        var s = new Settings { DestinationRoot = Path.Combine(w.Root, "Drive") };
        s.Folders.Add(new Folder { Path = Path.Combine(w.Root, "A"), Enabled = true, Mirror = true, MirrorFromDrive = true });
        s.Folders.Add(new Folder { Path = Path.Combine(w.Root, "B"), Enabled = true, Mirror = true });
        var saved = Path.Combine(w.Root, "saved.json");
        s.SaveTo(saved);
        var exported = Path.Combine(w.Root, "exported.json");
        s.Export(exported);
        foreach (var back in new[] { Settings.LoadFrom(saved), Settings.Import(exported) })
            Assert.Equal([true, false], back.Folders.Select(f => f.MirrorFromDrive));
        Assert.Contains("\"mirrorFrom\": \"drive\"", File.ReadAllText(exported));
        Assert.Contains("\"mirrorFrom\": \"mac\"", File.ReadAllText(exported));
        Assert.False(Settings.Import(exported).Folders[1].MirrorFromDrive);
    }

    [Fact]
    public void A_volume_has_a_name_even_for_a_folder_that_is_not_there_yet()
    {
        using var w = new World(populate: false);
        Assert.False(string.IsNullOrWhiteSpace(SyncModel.VolumeName(SyncModel.HomeFolder)));
        Assert.False(string.IsNullOrWhiteSpace(SyncModel.VolumeName(Path.Combine(w.Root, "not", "there", "yet"))));
        Assert.Equal(SyncModel.VolumeName(w.Root), SyncModel.VolumeName(Path.Combine(w.Root, "not", "there", "yet")));
        if (OperatingSystem.IsWindows()) Assert.Matches("^Drive [A-Z]$", SyncModel.VolumeName(w.Root));
        var (model, folder) = Make(w);
        using var _m = model;
        Assert.Equal(SyncModel.VolumeName(w.Src), model.SourceVolume(folder));
        Assert.Equal("Drive", model.DriveVolume);   // same volume as this computer: named by its folder
        Assert.Equal(SyncModel.VolumeName(model.SourceFolder), model.HomeVolume);
    }

    [Fact]
    public async Task Compare_reports_the_differences_without_changing_anything()
    {
        using var w = new World();
        var (model, folder) = Make(w, enabled: false);
        using var _m = model;
        World.Put(w.Dst, "a.txt", "drive version");
        var s = await model.Compare(folder);
        Assert.Equal(["only-on-drive.txt"], s.ExtraPaths);
        Assert.Contains(s.PlannedItems, i => i.Path == "a.txt" && i.Newer && i.TargetSize == 13);
        Assert.Equal(1, s.ReplacedCount);
        Assert.Equal("drive version", World.Get(w.Dst, "a.txt"));
        Assert.True(World.Has(w.Dst, "only-on-drive.txt"));
        Assert.False(World.Has(w.Dst, "sub/b.txt"));
    }

    [Fact]
    public async Task A_folders_place_is_relative_to_the_drive_and_a_change_copies_there()
    {
        using var w = new World();
        var (model, folder) = Make(w);
        using var _m = model;
        var root = Path.Combine(w.Root, "Drive");
        Assert.Equal("AppData/Roaming/Mine", model.RelativeDestination(Path.Combine(root, "AppData", "Roaming", "Mine")));
        Assert.Null(model.RelativeDestination(Path.Combine(w.Root, "Elsewhere", "Mine")));
        Assert.Null(model.RelativeDestination(root));
        Assert.Null(model.RelativeDestination(root + "-sibling"));
        folder.DriveNewerCount = 3;
        model.SetFolderDestination(folder, "AppData/Roaming/Mine");
        Assert.True(await model.WaitIdleAsync(TimeSpan.FromSeconds(15)));
        Assert.Equal("one", World.Get(root, "AppData/Roaming/Mine/a.txt"));
        Assert.Equal(0, folder.DriveNewerCount);
        Assert.Contains("\"destination\": \"AppData/Roaming/Mine\"", File.ReadAllText(Settings.FilePath));
        model.SetFolderDestination(folder, null);
        Assert.Equal("", folder.Destination);
    }

    [Fact]
    public void Choosing_a_drive_remembers_it_and_unplugged_known_drives_are_listed_after_the_connected_ones()
    {
        using var w = new World();
        var (model, _) = Make(w);
        using var _m = model;
        var gone = Path.Combine(w.Root, "Nowhere", "Backup");
        model.SetDestination(gone);
        model.SetDestination(Path.Combine(w.Root, "Drive"));
        Assert.Equal([Path.Combine(w.Root, "Drive"), gone], model.Settings.KnownDrives);
        var drives = model.Drives();
        var last = drives[^1];
        Assert.False(last.Mounted);
        Assert.Equal(gone, last.Path);
        Assert.Equal("Backup", last.Name);
        Assert.Equal(0, last.Free);
        var firstUnmounted = drives.ToList().FindIndex(d => !d.Mounted);
        Assert.DoesNotContain(drives.Skip(firstUnmounted), d => d.Mounted);
    }

    [Fact]
    public async Task Export_then_import_replaces_the_settings_and_remembers_the_drive()
    {
        using var w = new World();
        var (model, folder) = Make(w);
        using var _m = model;
        folder.Mirror = true;
        folder.Destination = "Own/Place";
        var file = Path.Combine(w.Root, "export.json");
        model.ExportSettings(file);
        Assert.Contains(model.Log, l => l.Text.StartsWith("Settings saved: "));
        folder.Mirror = false;
        folder.Destination = "";
        model.Settings.DestinationRoot = Path.Combine(w.Root, "Somewhere");
        model.ImportSettings(file);
        Assert.True(await model.WaitIdleAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(Path.Combine(w.Root, "Drive"), model.Settings.DestinationRoot);
        var came = model.Settings.Folders.Single(f => f.Path == w.Src);
        Assert.True(came.Mirror);
        Assert.Equal("Own/Place", came.Destination);
        Assert.Contains(Path.Combine(w.Root, "Drive"), model.Settings.KnownDrives);
        Assert.Contains(model.Log, l => l.Text.StartsWith("Settings loaded: "));
        Assert.Contains("Own/Place", File.ReadAllText(Settings.FilePath));  // saved
        File.WriteAllText(Path.Combine(w.Root, "bad.json"), "{}");
        Assert.Throws<InvalidDataException>(() => model.ImportSettings(Path.Combine(w.Root, "bad.json")));
        Assert.Equal(came, model.Settings.Folders.Single(f => f.Path == w.Src));  // a refused file changes nothing
    }

    [Fact]
    public void Another_source_folder_through_the_model_offers_its_folders_and_keeps_ticked_ones()
    {
        using var w = new World(populate: false);
        var home = Path.Combine(w.Root, "home");
        foreach (var n in new[] { "Documents", "Downloads" }) Directory.CreateDirectory(Path.Combine(home, n));
        var other = Path.Combine(w.Root, "other");
        Directory.CreateDirectory(Path.Combine(other, "Projects"));
        using var model = new SyncModel(new Settings());
        Assert.Equal(["Documents", "Downloads"], model.Settings.Folders.Select(f => f.Name));
        model.Settings.Folders.Single(f => f.Name == "Downloads").Enabled = true;
        model.SetSourceRoot(other);
        Assert.Equal(["Downloads", "Projects"], model.Settings.Folders.Select(f => f.Name).Order());
        Assert.Equal(other, model.SourceFolder);
        Assert.Contains("\"sourceRoot\"", File.ReadAllText(Settings.FilePath));
        model.SetSourceRoot(home);
        Assert.Equal(home, model.SourceFolder);
        Assert.Equal("", model.Settings.SourceRoot);
    }
}

public class ExcludedStartTests
{
    [Fact]
    public void A_pass_that_starts_inside_an_excluded_folder_copies_nothing()
    {
        using var w = new World(populate: false);
        World.Put(w.Src, "node_modules/pkg/new.js", "x");
        var engine = new Engine { ReserveBytes = 0, Excluded = ["node_modules"] };
        // Both separators, whatever the system: "node_modules\\pkg" is what Windows gives.
        foreach (var relative in new[] { "node_modules/pkg", "node_modules\\pkg" })
            Assert.Equal(0, engine.SyncSource(w.Src, w.Dst, relative, false).Copied);
        Assert.False(World.Has(w.Dst, "node_modules"));
    }
}

public class LiveListTests
{
    [Fact]
    public void The_list_follows_the_home_folder()
    {
        using var w = new World(populate: false);
        var home = Path.Combine(w.Root, "home");
        foreach (var n in new[] { "Documents", "Gone Soon", "Ticked Gone" }) Directory.CreateDirectory(Path.Combine(home, n));
        var s = new Settings();
        s.MergeHomeFolders(home);
        s.Folders.First(f => f.Name == "Ticked Gone").Enabled = true;
        Directory.Delete(Path.Combine(home, "Gone Soon"));
        Directory.Delete(Path.Combine(home, "Ticked Gone"));
        Directory.CreateDirectory(Path.Combine(home, "New Here"));
        s.MergeHomeFolders(home);
        var names = s.Folders.Select(f => f.Name).ToList();
        Assert.DoesNotContain("Gone Soon", names);
        Assert.Contains("Ticked Gone", names);
        Assert.Contains("New Here", names);
    }
}
