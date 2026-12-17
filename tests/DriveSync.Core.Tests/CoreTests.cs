using System.Globalization;
using System.Text.Json;
using DriveSync.Core;

namespace DriveSync.Core.Tests;

public class LocTests
{
    [Fact]
    public void Windows_and_Linux_say_computer_where_the_Mac_says_Mac()
    {
        using var w = new World(populate: false);
        w.Pin("DRIVESYNC_PLATFORM", "pc");
        w.Pin("DRIVESYNC_LANG", "ru");
        Assert.Equal("Забрать всё на компьютер", Loc.L("Забрать всё на мак"));
        Assert.Equal("Docs: на компьютер забрано 3 (1.0 КБ)", Loc.F("%@: на мак забрано %lld (%@)", "Docs", 3L, Loc.FormatBytes(1024)));
        w.Pin("DRIVESYNC_LANG", "en");
        Assert.Equal("Not on this computer", Loc.L("Нет на маке"));
        Assert.Equal("Folders", Loc.L("Папки"));
        // Every overlaid key is a real key of the Mac texts.
        foreach (var key in new[] { "Забрать всё на мак", "Нет на маке", "%@: на мак забрано %lld (%@)" })
            Assert.True(Loc.Table.ContainsKey(key), key);
    }

    [Fact]
    public void English_is_the_default()
    {
        using var w = new World(populate: false);
        w.Pin("DRIVESYNC_LANG", null);
        CultureInfo.CurrentUICulture = new CultureInfo("en-US");
        Assert.Equal("Folders", Loc.L("Папки"));
        Assert.Equal("Нет такого ключа", Loc.L("Нет такого ключа"));
    }

    [Fact]
    public void A_Russian_system_or_DRIVESYNC_LANG_ru_gives_the_key_as_it_is()
    {
        using var w = new World(populate: false);
        w.Pin("DRIVESYNC_LANG", null);
        CultureInfo.CurrentUICulture = new CultureInfo("ru-RU");
        Assert.Equal("Папки", Loc.L("Папки"));
        CultureInfo.CurrentUICulture = new CultureInfo("en-US");
        Assert.Equal("Folders", Loc.L("Папки"));
        w.Pin("DRIVESYNC_LANG", "ru");
        Assert.Equal("Папки", Loc.L("Папки"));
        // the variable beats the system language, as in the Mac version
        CultureInfo.CurrentUICulture = new CultureInfo("ru-RU");
        w.Pin("DRIVESYNC_LANG", "en");
        Assert.Equal("Folders", Loc.L("Папки"));
    }

    private static string SourceFile([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;

    [Fact]
    public void Every_hole_of_the_Mac_texts_is_filled_including_ld()
    {
        using var w = new World(populate: false);
        w.Pin("DRIVESYNC_LANG", "ru");
        Assert.Equal("Выбрано папок: 5", Loc.F("Выбрано папок: %ld", 5L));
        Assert.DoesNotContain("%", Loc.F("%@: %lld · %lu · %d · %ld", "a", 1L, 2UL, 3, 4L));
    }

    [Fact]
    public void The_table_has_the_Mac_keys_and_each_keeps_its_placeholders()
    {
        // The same keys as the Mac app's DSStrings.m, so the three apps say the same things.
        // Found from this source file, not from the build output (CI builds into a temporary artifacts folder).
        var dir = new DirectoryInfo(Path.GetDirectoryName(SourceFile())!);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Sources", "DSStrings.m"))) dir = dir.Parent;
        if (dir == null)
        {
            // A checkout without the Mac sources (the tests copied elsewhere): the placeholders are still checked below.
            foreach (var (k, v) in Loc.Table) Assert.Equal(k.Count(c => c == '%'), v.Count(c => c == '%'));
            return;
        }
        var mac = System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(Path.Combine(dir.FullName, "Sources", "DSStrings.m")),
                                                                "@\"((?:[^\"\\\\]|\\\\.)*)\"\\s*:")
            .Select(m => m.Groups[1].Value.Replace("\\n", "\n")).ToHashSet();
        Assert.Equal(mac.Count, Loc.Table.Count);
        Assert.All(mac, k => Assert.True(Loc.Table.ContainsKey(k), k));
        foreach (var (key, value) in Loc.Table)
        {
            Assert.Equal(key.Count(c => c == '%'), value.Count(c => c == '%'));
            Assert.Equal(System.Text.RegularExpressions.Regex.Matches(key, "%@").Count, System.Text.RegularExpressions.Regex.Matches(value, "%@").Count);
        }
    }

    [Fact]
    public void Placeholders_are_filled_in_order()
    {
        using var w = new World(populate: false);
        Assert.Equal("Downloads: 3 files copied (1.5 KB)", Loc.F("%@: скопировано %lld (%@)", "Downloads", 3, Loc.FormatBytes(1536)));
        Assert.Equal("42% · 1 MB of 2 MB", Loc.F("%.0f%% · %@ из %@", 42.2, "1 MB", "2 MB"));
        w.Pin("DRIVESYNC_LANG", "ru");
        Assert.Equal("Downloads: скопировано 3 (1.5 КБ)", Loc.F("%@: скопировано %lld (%@)", "Downloads", 3, Loc.FormatBytes(1536)));
    }

    [Fact]
    public void Bytes_are_formatted_like_the_Mac_version()
    {
        using var w = new World(populate: false);
        Assert.Equal("300 B", Loc.FormatBytes(300));
        Assert.Equal("1.0 KB", Loc.FormatBytes(1024));
        Assert.Equal("12 MB", Loc.FormatBytes(12.4 * 1024 * 1024));
        Assert.Equal("2.5 GB", Loc.FormatBytes(2.5 * 1024 * 1024 * 1024));
    }
}

public class SettingsTests
{
    private const string MacFile = """
    {
      "autoSync" : false,
      "destinationRoot" : "\/Volumes\/Backup",
      "excluded" : [
        "node_modules",
        "*.nosync"
      ],
      "folders" : [
        {
          "custom" : true,
          "driveNewerBytes" : 5000000000,
          "driveNewerCount" : 2,
          "driveNewerItems" : [
            { "newer" : true, "path" : "a\/b.txt", "size" : 10 },
            { "newer" : false, "path" : "Фото\/ё.txt", "size" : 5000 }
          ],
          "enabled" : true,
          "lastCopied" : 5,
          "lastErrorList" : [ "~\/x.txt — Permission denied" ],
          "lastErrors" : 1,
          "lastSync" : 1766000000.5,
          "path" : "\/Users\/k\/Documents"
        },
        { "enabled" : 0, "path" : "\/Users\/k\/Music" },
        { "enabled" : true }
      ],
      "theme" : "light"
    }
    """;

    [Fact]
    public void A_file_in_the_Mac_format_is_read_without_loss()
    {
        using var w = new World(populate: false);
        File.WriteAllText(Settings.FilePath, MacFile);
        var s = Settings.Load();
        Assert.False(s.AutoSync);
        Assert.Equal("/Volumes/Backup", s.DestinationRoot);
        Assert.Equal("light", s.Theme);
        Assert.Equal(["node_modules", "*.nosync"], s.Excluded);
        Assert.Equal(2, s.Folders.Count);  // the entry without a path is dropped, as on the Mac
        var f = s.Folders[0];
        Assert.True(f.Enabled);
        Assert.True(f.Custom);
        Assert.Equal("/Users/k/Documents", f.Path);
        Assert.Equal("Documents", f.Name);
        Assert.Equal(5, f.LastCopied);
        Assert.Equal(1, f.LastErrors);
        Assert.Equal(2, f.DriveNewerCount);
        Assert.Equal(5_000_000_000, f.DriveNewerBytes);
        Assert.Equal([new DriveItem("a/b.txt", 10, true), new DriveItem("Фото/ё.txt", 5000, false)], f.DriveNewerItems);
        Assert.Equal(["~/x.txt — Permission denied"], f.LastErrorList);
        Assert.Equal(DateTime.UnixEpoch.AddSeconds(1766000000.5), f.LastSync);
        Assert.False(s.Folders[1].Enabled);
        Assert.Null(s.Folders[1].LastSync);
    }

    [Fact]
    public void Saving_writes_the_same_keys_and_reading_it_back_loses_nothing()
    {
        using var w = new World(populate: false);
        File.WriteAllText(Settings.FilePath, MacFile);
        var s = Settings.Load();
        File.Delete(Settings.FilePath);
        s.Save();
        using var doc = JsonDocument.Parse(File.ReadAllText(Settings.FilePath));
        var root = doc.RootElement;
        Assert.Equal(["autoSync", "destinationRoot", "excluded", "folders", "ready", "theme"], root.EnumerateObject().Select(p => p.Name));
        Assert.Equal(["custom", "driveNewerBytes", "driveNewerCount", "driveNewerItems", "enabled", "lastCopied", "lastErrorList", "lastErrors", "lastSync", "mirrorFrom", "path"],
            root.GetProperty("folders")[0].EnumerateObject().Select(p => p.Name));
        Assert.Equal(["newer", "path", "size"], root.GetProperty("folders")[0].GetProperty("driveNewerItems")[0].EnumerateObject().Select(p => p.Name));
        Assert.DoesNotContain("lastSync", root.GetProperty("folders")[1].EnumerateObject().Select(p => p.Name));
        Assert.Equal(1766000000.5, root.GetProperty("folders")[0].GetProperty("lastSync").GetDouble());
        Assert.Contains("Фото/ё.txt", File.ReadAllText(Settings.FilePath));  // not escaped into \uXXXX
        var again = Settings.Load();
        Assert.Equal(s.DestinationRoot, again.DestinationRoot);
        Assert.Equal(s.Folders[0].DriveNewerItems, again.Folders[0].DriveNewerItems);
        Assert.Equal(s.Folders[0].LastSync, again.Folders[0].LastSync);
        Assert.Equal(s.Folders[0].LastErrorList, again.Folders[0].LastErrorList);
        Assert.Equal(s.Excluded, again.Excluded);
    }

    [Fact]
    public void A_missing_or_broken_file_gives_the_defaults()
    {
        using var w = new World(populate: false);
        Assert.Equal(["node_modules", ".venv", "DerivedData", "*.nosync"], Settings.Load().Excluded);
        File.WriteAllText(Settings.FilePath, "{ not json");
        var s = Settings.Load();
        Assert.True(s.AutoSync);
        Assert.Equal("dark", s.Theme);
        Assert.Empty(s.Folders);
    }

    [Fact]
    public void The_settings_path_follows_the_platform_and_DRIVESYNC_SETTINGS_overrides_it()
    {
        using var w = new World(populate: false);
        Assert.Equal(Path.Combine(w.Root, "settings.json"), Settings.FilePath);
        w.Pin("DRIVESYNC_SETTINGS", null);
        if (OperatingSystem.IsWindows())
            Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DriveSync", "settings.json"), Settings.FilePath);
        else
            Assert.Equal(Path.Combine(w.Root, "xdg-config", "DriveSync", "settings.json"), Settings.FilePath);
    }

    [Fact]
    public void FolderContaining_finds_the_folder_of_a_path()
    {
        var s = new Settings();
        s.Folders.Add(new Folder { Path = "/data/Docs" });
        Assert.NotNull(s.FolderContaining("/data/Docs"));
        Assert.NotNull(s.FolderContaining("/data/Docs/a/b"));
        Assert.Null(s.FolderContaining("/data/Docs2"));
    }

    [Fact]
    public void Home_folders_sort_the_usual_ones_first_then_by_name_then_custom_ones()
    {
        using var w = new World(populate: false);
        var home = Path.Combine(w.Root, "home");
        foreach (var d in new[] { "Pictures", "zeta", "Alpha", "Downloads", "Desktop", "Project 10", "Project 2" }) Directory.CreateDirectory(Path.Combine(home, d));
        var s = new Settings();
        s.Folders.Add(new Folder { Path = Path.Combine(w.Root, "elsewhere", "Backup"), Custom = true });
        s.MergeHomeFolders(home);
        Assert.Equal(["Desktop", "Downloads", "Pictures", "Alpha", "Project 2", "Project 10", "zeta", "Backup"], s.Folders.Select(f => f.Name));
        s.MergeHomeFolders(home);
        Assert.Equal(8, s.Folders.Count);  // merging again adds nothing
    }
}

public class PlatformTests
{
    [Fact]
    public void The_volume_of_a_folder_is_described()
    {
        using var w = new World(populate: false);
        var v = Platform.VolumeInfo(w.Root);
        Assert.NotNull(v);
        Assert.True(v!.Value.Total > 0);
        Assert.True(v.Value.Free > 0);
        Assert.False(string.IsNullOrEmpty(v.Value.Name));
        Assert.True(Platform.FreeBytes(Path.Combine(w.Root, "not", "there", "yet")) > 0);
    }

    [Fact]
    public void The_home_folder_is_the_profile_unless_DRIVESYNC_HOME_says_otherwise()
    {
        using var w = new World(populate: false);
        Assert.Equal(Path.Combine(w.Root, "home"), SyncModel.HomeFolder);
        w.Pin("DRIVESYNC_HOME", null);
        Assert.Equal(Platform.HomeFolder, SyncModel.HomeFolder);
        Assert.False(string.IsNullOrEmpty(Platform.HomeFolder));
    }

    [Fact]
    public void Paths_inside_the_home_are_shown_with_a_tilde()
    {
        using var w = new World(populate: false);
        var home = Path.Combine(w.Root, "home");
        Assert.Equal("~", Loc.Abbreviate(home));
        Assert.Equal("~" + Path.DirectorySeparatorChar + "Docs", Loc.Abbreviate(Path.Combine(home, "Docs")));
        Assert.Equal(Path.Combine(w.Root, "other"), Loc.Abbreviate(Path.Combine(w.Root, "other")));
    }
}

public class WatcherTests
{
    [Fact]
    public void A_new_file_reports_its_folder_not_recursive()
    {
        using var w = new World(populate: false);
        Directory.CreateDirectory(Path.Combine(w.Src, "sub"));
        var seen = new System.Collections.Concurrent.ConcurrentBag<(string, bool)>();
        using var watcher = new Watcher([w.Src], (p, r) => seen.Add((p, r)));
        Thread.Sleep(300);
        World.Put(w.Src, "sub/new.txt", "x");
        var end = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < end && !seen.Any(s => !s.Item2 && Path.GetFullPath(s.Item1) == Path.GetFullPath(Path.Combine(w.Src, "sub")))) Thread.Sleep(50);
        Assert.Contains(seen, s => !s.Item2 && Path.GetFullPath(s.Item1) == Path.GetFullPath(Path.Combine(w.Src, "sub")));
    }

    [Fact]
    public void After_Stop_nothing_is_reported()
    {
        using var w = new World(populate: false);
        Directory.CreateDirectory(w.Src);
        var count = 0;
        var watcher = new Watcher([w.Src], (_, _) => Interlocked.Increment(ref count));
        watcher.Stop();
        World.Put(w.Src, "x.txt", "x");
        Thread.Sleep(500);
        Assert.Equal(0, count);
    }
}

public class ModelTests
{
    private static (SyncModel Model, World W, Folder Folder) Make(World w, bool driveThere = true, bool autoSync = true, TimeSpan? settle = null, TimeSpan? poll = null)
    {
        var settings = new Settings { DestinationRoot = Path.Combine(w.Root, "Drive"), AutoSync = autoSync, Ready = true, Excluded = ["node_modules", "*.nosync"] };
        var folder = new Folder { Path = w.Src, Enabled = true };
        settings.Folders.Add(folder);
        if (!driveThere) Directory.Delete(Path.Combine(w.Root, "Drive"), true);
        var model = new SyncModel(settings) { SettleDelay = settle ?? TimeSpan.FromMilliseconds(150), DrivePollInterval = poll ?? TimeSpan.FromMilliseconds(100) };
        return (model, w, folder);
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
    public async Task SyncAll_copies_logs_and_records_the_pass()
    {
        using var w = new World();
        var (model, _, folder) = Make(w);
        using var _m = model;
        model.SyncAll();
        Assert.True(await model.WaitIdleAsync(TimeSpan.FromSeconds(15)));
        Assert.Equal("one", World.Get(w.Dst, "a.txt"));
        Assert.Equal(3, folder.LastCopied);
        Assert.Equal(0, folder.LastErrors);
        Assert.NotNull(folder.LastSync);
        Assert.Equal(3, model.SessionCopied);
        Assert.Contains(model.Log, l => l.Level == 1 && l.Text.StartsWith("Downloads: 3 files copied ("));
        Assert.True(File.Exists(Settings.FilePath));  // saved after the pass
    }

    [Fact]
    public async Task A_whole_pass_checks_the_drive_the_other_way_and_PullFolder_takes_it()
    {
        using var w = new World();
        var (model, _, folder) = Make(w);
        using var _m = model;
        model.SyncAll();
        Assert.True(await model.WaitIdleAsync(TimeSpan.FromSeconds(15)));
        Assert.Equal(1, folder.DriveNewerCount);
        Assert.Equal(1, model.DriveNewerTotal);
        Assert.Equal(["only-on-drive.txt"], folder.DriveNewerItems.Select(i => i.Path));
        // The two sides are named by their volumes, the same on every system.
        var here = SyncModel.VolumeName(w.Src);
        var there = model.DriveVolume;   // both sides on one volume here: the drive side is named by its folder
        Assert.Contains(model.Log, l => l.Text == $"Downloads: {there} has files newer than {here}: 1 (7 B)");
        model.PullFolder(folder);
        Assert.True(await model.WaitIdleAsync(TimeSpan.FromSeconds(15)));
        Assert.Equal("keep me", World.Get(w.Src, "only-on-drive.txt"));
        Assert.Equal(0, folder.DriveNewerCount);
        Assert.Equal(0, model.DriveNewerTotal);
        Assert.Contains(model.Log, l => l.Text == $"Downloads: taken onto {here}: 1 (7 B)" && l.Level == 1);
        Assert.Contains(model.Log, l => l.Text == $"Downloads: taking from {there} onto {here}");
    }

    [Fact]
    public async Task A_manual_pass_with_nothing_to_do_says_so()
    {
        using var w = new World();
        var (model, _, folder) = Make(w);
        using var _m = model;
        model.SyncFolder(folder);
        Assert.True(await model.WaitIdleAsync(TimeSpan.FromSeconds(15)));
        model.SyncFolder(folder);
        Assert.True(await model.WaitIdleAsync(TimeSpan.FromSeconds(15)));
        Assert.Contains(model.Log, l => l.Text == "Downloads: all on the drive already (3 files)");
    }

    [Fact]
    public void Without_the_drive_nothing_runs_and_the_log_says_why()
    {
        using var w = new World();
        var (model, _, folder) = Make(w, driveThere: false);
        using var _m = model;
        model.SyncAll();
        model.SyncFolder(folder);
        Assert.True(model.IsIdle);
        Assert.Equal(2, model.Log.Count(l => l.Level == 2 && l.Text.EndsWith("not connected")));
        Assert.Null(model.DriveName());
        Assert.False(model.ExistsOnDrive(folder));
    }

    [Fact]
    public void The_log_keeps_500_lines_newest_first_and_can_be_cleared()
    {
        using var w = new World();
        var (model, _, _) = Make(w, driveThere: false);
        using var _m = model;
        for (var i = 0; i < 510; i++) model.SyncAll();
        Assert.Equal(500, model.Log.Count);
        Assert.True(model.Log[0].Date >= model.Log[^1].Date);
        var changed = 0;
        model.Changed += () => changed++;
        model.ClearLog();
        Assert.Empty(model.Log);
        Assert.True(Wait(() => Volatile.Read(ref changed) == 1));
    }

    [Fact]
    public void Folders_are_added_ticked_and_only_custom_ones_are_removed()
    {
        using var w = new World();
        Directory.CreateDirectory(Path.Combine(w.Root, "home", "Music"));
        var settings = new Settings { DestinationRoot = Path.Combine(w.Root, "Plugged") };
        using var model = new SyncModel(settings);
        Assert.Equal(["Music"], settings.Folders.Select(f => f.Name));
        var music = settings.Folders[0];
        model.RemoveFolder(music);
        Assert.Single(settings.Folders);
        model.SetFolderEnabled(music, true);
        Assert.True(music.Enabled);
        var mine = Path.Combine(w.Root, "elsewhere", "Mine");
        Directory.CreateDirectory(mine);
        model.AddFolder(mine);
        var added = settings.Folders.Single(f => f.Custom);
        Assert.True(added.Enabled);
        model.AddFolder(mine);
        Assert.Equal(2, settings.Folders.Count);
        model.RemoveFolder(added);
        Assert.Equal(["Music"], settings.Folders.Select(f => f.Name));
        Assert.Equal(["Music"], Settings.Load().Folders.Select(f => f.Name));
    }

    [Fact]
    public void Excluded_text_is_split_on_commas_and_trimmed()
    {
        using var w = new World();
        using var model = new SyncModel(new Settings());
        model.SetExcludedText(" node_modules ,, *.nosync,  build ");
        Assert.Equal(["node_modules", "*.nosync", "build"], model.Settings.Excluded);
        Assert.Equal(["node_modules", "*.nosync", "build"], Settings.Load().Excluded);
    }

    [Fact]
    public async Task First_launch_copies_nothing_until_SyncAll_starts_it()
    {
        using var w = new World();
        var (model, _, _) = Make(w);
        using var _m = model;
        model.Settings.Ready = false;
        model.Start();
        Thread.Sleep(600);
        Assert.False(model.Running);
        Assert.False(World.Has(w.Dst, "a.txt"));
        Assert.Contains(model.Log, l => l.Text.Contains("Start Syncing"));
        model.SyncAll();
        Assert.True(Wait(() => World.Has(w.Dst, "a.txt")));
        Assert.True(await model.WaitIdleAsync(TimeSpan.FromSeconds(15)));
        Assert.True(model.Settings.Ready);
        Assert.Contains(model.Log, l => l.Text == "Syncing started");
        Assert.True(Settings.Load().Ready);
    }

    [Fact]
    public void New_settings_are_not_started_and_old_ones_with_a_drive_and_a_ticked_folder_are()
    {
        Assert.False(new Settings().Ready);
        using var w = new World();
        var path = Path.Combine(w.Root, "s.json");
        File.WriteAllText(path, "{\"destinationRoot\":\"/Volumes/X\",\"folders\":[{\"path\":\"/tmp/a\",\"enabled\":true}]}");
        Assert.True(Settings.LoadFrom(path).Ready);
        File.WriteAllText(path, "{\"destinationRoot\":\"/Volumes/X\",\"folders\":[{\"path\":\"/tmp/a\",\"enabled\":false}]}");
        Assert.False(Settings.LoadFrom(path).Ready);
        File.WriteAllText(path, "{\"destinationRoot\":\"/Volumes/X\",\"ready\":false,\"folders\":[{\"path\":\"/tmp/a\",\"enabled\":true}]}");
        Assert.False(Settings.LoadFrom(path).Ready);
    }

    [Fact]
    public async Task A_change_is_copied_after_a_quiet_moment()
    {
        using var w = new World();
        var (model, _, _) = Make(w);
        using var _m = model;
        model.Start();
        Assert.True(await model.WaitIdleAsync(TimeSpan.FromSeconds(15)));
        Assert.True(World.Has(w.Dst, "a.txt"));
        Thread.Sleep(300);
        World.Put(w.Src, "sub/later.txt", "made while watching");
        Assert.True(Wait(() => World.Has(w.Dst, "sub/later.txt") && File.ReadAllText(Path.Combine(w.Dst, "sub", "later.txt")) == "made while watching"));
    }

    [Fact]
    public async Task A_change_in_an_excluded_folder_is_ignored()
    {
        using var w = new World();
        var (model, _, _) = Make(w);
        using var _m = model;
        model.Start();
        Assert.True(await model.WaitIdleAsync(TimeSpan.FromSeconds(15)));
        Thread.Sleep(300);
        World.Put(w.Src, "node_modules/pkg/new.js", "x");
        // Windows reports the new folder itself and a pass may run; what counts is that nothing of it arrives.
        Thread.Sleep(1200);
        Assert.True(await model.WaitIdleAsync(TimeSpan.FromSeconds(15)));
        Assert.False(World.Has(w.Dst, "node_modules"),
            "node_modules reached the drive. Log:\n" + string.Join("\n", model.Log.Select(l => l.Text)));
    }

    [Fact]
    public async Task When_the_drive_appears_a_full_pass_starts_and_when_it_goes_the_model_stops()
    {
        using var w = new World();
        var (model, _, _) = Make(w, driveThere: false);
        using var _m = model;
        model.Start();
        Assert.Contains(model.Log, l => l.Text == "Drive Drive not connected — waiting");
        Directory.CreateDirectory(Path.Combine(w.Root, "Drive"));
        Assert.True(Wait(() => World.Has(w.Dst, "a.txt")));
        Assert.True(await model.WaitIdleAsync(TimeSpan.FromSeconds(15)));
        Assert.Contains(model.Log, l => l.Text == "Drive Drive connected");
        Directory.Delete(Path.Combine(w.Root, "Drive"), true);
        Assert.True(Wait(() => model.Log.Any(l => l.Text == "Drive Drive disconnected" && l.Level == 2)));
    }

    [Fact]
    public async Task SetDestination_stops_and_follows_the_new_drive()
    {
        using var w = new World();
        var (model, _, folder) = Make(w);
        using var _m = model;
        var other = Path.Combine(w.Root, "Other");
        Directory.CreateDirectory(other);
        model.SetDestination(other);
        Assert.True(await model.WaitIdleAsync(TimeSpan.FromSeconds(15)));
        Assert.Equal(other, model.Settings.DestinationRoot);
        Assert.Equal("one", File.ReadAllText(Path.Combine(other, "Downloads", "a.txt")));
        Assert.True(model.ExistsOnDrive(folder));
        Assert.False(string.IsNullOrEmpty(model.DriveName()!.Value.Name));
    }

    [Fact]
    public void Stop_empties_the_queue_and_says_so()
    {
        using var w = new World();
        var (model, _, folder) = Make(w);
        using var _m = model;
        model.SyncFolder(folder);
        model.Stop();
        Assert.Contains(model.Log, l => l.Text == "Stopped");
        Assert.Empty(model.QueuedPaths);
    }

    [Fact]
    public async Task Events_go_through_the_synchronization_context_of_the_model()
    {
        using var w = new World();
        var posts = new List<int>();
        var context = new CountingContext(posts);
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(context);
        SyncModel model;
        Folder folder;
        try { (model, _, folder) = Make(w); }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
        using var _m = model;
        var changes = 0;
        model.Changed += () => changes++;
        model.SyncFolder(folder);
        Assert.True(await model.WaitIdleAsync(TimeSpan.FromSeconds(15)));
        Assert.True(Wait(() => context.Count > 0));
        Assert.True(Wait(() => changes > 0));
    }

    private sealed class CountingContext(List<int> posts) : SynchronizationContext
    {
        private int _count;
        public int Count => Volatile.Read(ref _count);
        public override void Post(SendOrPostCallback d, object? state)
        {
            Interlocked.Increment(ref _count);
            lock (posts) posts.Add(1);
            ThreadPool.QueueUserWorkItem(_ => d(state));
        }
    }
}
