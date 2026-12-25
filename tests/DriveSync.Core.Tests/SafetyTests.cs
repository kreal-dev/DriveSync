using System.Diagnostics;
using DriveSync.Core;

namespace DriveSync.Core.Tests;

/// <summary>A mirror never takes "the source cannot be asked" for "the source does not have it", and never empties a copy
/// because the source went away.</summary>
public class MirrorGuardTests
{
    private static Engine Mirror() => new() { ReserveBytes = 0, Mirror = true, TrashReplaced = true };

    /// <summary>A source and its finished mirror: keep.txt, locked/in.txt, locked/deep/er.txt.</summary>
    private static (string Src, string Dst) Pair(World w)
    {
        var src = Path.Combine(w.Root, "Mac", "Guard");
        var dst = Path.Combine(w.Root, "Drive", "Guard");
        World.Put(src, "keep.txt", "keep");
        World.Put(src, "locked/in.txt", "in");
        World.Put(src, "locked/deep/er.txt", "deeper");
        var s = Mirror().SyncSource(src, dst, "", true);
        Assert.Equal(3, s.Copied);
        return (src, dst);
    }

    [Fact]
    public void An_error_from_the_source_is_unknown_not_missing()
    {
        using var w = new World(populate: false);
        var (src, dst) = Pair(w);
        World.Put(dst, "stale.txt", "a real extra");
        // The source answers with an input/output error for one folder (a failing drive), honestly for the rest.
        var engine = Mirror();
        var bad = Path.Combine(src, "locked");
        engine.ProbeSource = path => path.StartsWith(bad, StringComparison.Ordinal) ? Engine.Presence.Unknown
            : File.Exists(path) || Directory.Exists(path) ? Engine.Presence.There : Engine.Presence.Missing;
        var s = engine.SyncSource(src, dst, "", true);
        Assert.True(World.Has(dst, "locked/in.txt"));
        Assert.True(World.Has(dst, "locked/deep/er.txt"));
        Assert.False(World.Has(dst, "stale.txt"));   // what the source really lacks still goes
        Assert.Single(s.TrashedPaths);
        Assert.Contains(s.Errors, e => e.Contains("locked") && e.Contains("its copy is left as it is"));
        Assert.DoesNotContain("locked/", s.ExtraPaths);
    }

    [Fact]
    public void A_source_folder_that_cannot_be_read_keeps_its_copy()
    {
        if (OperatingSystem.IsWindows()) return;   // permission bits; the case above covers the engine there
        using var w = new World(populate: false);
        var (src, dst) = Pair(w);
        World.Put(dst, "stale.txt", "a real extra");
        var locked = Path.Combine(src, "locked");
        // Permission denied for everything inside: an error, not "no such file".
        File.SetUnixFileMode(locked, UnixFileMode.None);
        Stats s;
        try { s = Mirror().SyncSource(src, dst, "", true); }
        finally { File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); }
        Assert.True(World.Has(dst, "locked/in.txt"));
        Assert.True(World.Has(dst, "locked/deep/er.txt"));
        Assert.False(World.Has(dst, "stale.txt"));
        Assert.Single(s.TrashedPaths);
        Assert.NotEmpty(s.Errors);
    }

    [Fact]
    public void The_real_file_system_says_missing_only_for_what_is_not_there()
    {
        using var w = new World(populate: false);
        var (src, _) = Pair(w);
        var engine = Mirror();
        Assert.Equal(Engine.Presence.There, engine.Ask(Path.Combine(src, "keep.txt"), out _));
        Assert.Equal(Engine.Presence.There, engine.Ask(Path.Combine(src, "locked"), out _));
        Assert.Equal(Engine.Presence.Missing, engine.Ask(Path.Combine(src, "nope.txt"), out _));
        Assert.Equal(Engine.Presence.Missing, engine.Ask(Path.Combine(src, "no folder", "nope.txt"), out _));
        // A file where a folder would be ("not a directory"): an absence too.
        Assert.Equal(Engine.Presence.Missing, engine.Ask(Path.Combine(src, "keep.txt", "inside.txt"), out _));
        if (OperatingSystem.IsWindows()) return;
        var locked = Path.Combine(src, "locked");
        File.SetUnixFileMode(locked, UnixFileMode.None);
        try
        {
            Assert.Equal(Engine.Presence.Unknown, engine.Ask(Path.Combine(locked, "in.txt"), out var why));
            Assert.NotEqual("", why);
            Assert.Equal(Engine.Presence.Unknown, engine.Ask(Path.Combine(locked, "never was.txt"), out _));
        }
        finally { File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); }
    }

    [Fact]
    public void A_source_replaced_by_an_empty_folder_mid_pass_trashes_nothing()
    {
        using var w = new World(populate: false);
        var (src, dst) = Pair(w);
        World.Put(dst, "stale.txt", "extra");
        var away = src + "-away";
        var pulled = false;
        var engine = Mirror();
        // A drive pulled out while the pass runs: its files are gone and an empty folder sits at the path.
        engine.IsCancelled = () =>
        {
            if (pulled) return false;
            pulled = true;
            Directory.Move(src, away);
            Directory.CreateDirectory(src);
            return false;
        };
        var s = engine.SyncSource(src, dst, "", true);
        Assert.True(pulled);
        Assert.Empty(s.TrashedPaths);
        Assert.False(s.ExtrasHeld);   // refused outright, not a question
        foreach (var rel in new[] { "keep.txt", "locked/in.txt", "locked/deep/er.txt", "stale.txt" }) Assert.True(World.Has(dst, rel), rel);
        Assert.Contains(s.Errors, e => e.Contains("the mirror moved nothing to the Trash"));
    }

    [Fact]
    public void A_source_that_is_gone_trashes_nothing()
    {
        using var w = new World(populate: false);
        var (src, dst) = Pair(w);
        var engine = Mirror();
        var asked = 0;
        // Everything answers "no such file" from the moment extras are looked for, and the folder itself is gone.
        engine.IsCancelled = () =>
        {
            if (++asked == 2) Directory.Move(src, src + "-away");
            return false;
        };
        var s = engine.SyncSource(src, dst, "", true);
        Assert.True(asked >= 2);
        Assert.Empty(s.TrashedPaths);
        foreach (var rel in new[] { "keep.txt", "locked/in.txt", "locked/deep/er.txt" }) Assert.True(World.Has(dst, rel), rel);
        Assert.NotEmpty(s.Errors);
    }

    [Fact]
    public void An_extra_is_asked_about_once_more_before_it_goes()
    {
        using var w = new World(populate: false);
        var (src, dst) = Pair(w);
        World.Put(dst, "flaky.txt", "the source has it after all");
        World.Put(dst, "stale.txt", "extra");
        var engine = Mirror();
        var first = true;
        // Missing when the extras are listed, there when the moment comes: a source that came back.
        engine.ProbeSource = path =>
        {
            if (Path.GetFileName(path) == "flaky.txt")
            {
                if (first) { first = false; return Engine.Presence.Missing; }
                return Engine.Presence.There;
            }
            return File.Exists(path) || Directory.Exists(path) ? Engine.Presence.There : Engine.Presence.Missing;
        };
        var s = engine.SyncSource(src, dst, "", true);
        Assert.True(World.Has(dst, "flaky.txt"));
        Assert.False(World.Has(dst, "stale.txt"));
        Assert.Single(s.TrashedPaths);
    }

    [Fact]
    public void An_empty_source_does_not_empty_the_copy_by_itself()
    {
        using var w = new World(populate: false);
        var src = Path.Combine(w.Root, "Mac", "Held");
        var dst = Path.Combine(w.Root, "Drive", "Held");
        Directory.CreateDirectory(src);
        World.Put(dst, "one.txt", "1");
        World.Put(dst, "two/2.txt", "2");
        var s = Mirror().SyncSource(src, dst, "", true);
        Assert.True(s.ExtrasHeld);
        Assert.Equal(2, s.ExtraCount);
        Assert.Empty(s.TrashedPaths);
        Assert.True(World.Has(dst, "one.txt"));
        Assert.True(World.Has(dst, "two/2.txt"));
        // A subfolder emptied on purpose is ordinary work for the watcher's pass of that folder.
        Directory.CreateDirectory(Path.Combine(src, "two"));
        World.Put(src, "one.txt", "1");
        s = Mirror().SyncSource(src, dst, "two", false);
        Assert.False(s.ExtrasHeld);
        Assert.False(World.Has(dst, "two/2.txt"));
    }

    [Fact]
    public void Most_of_a_big_copy_going_at_once_waits_for_the_users_yes()
    {
        using var w = new World(populate: false);
        var src = Path.Combine(w.Root, "Mac", "Held");
        var dst = Path.Combine(w.Root, "Drive", "Held");
        World.Put(src, "stay.txt", "stay");
        for (var i = 0; i < 60; i++) World.Put(dst, $"many/{i:00}.txt", "m");
        var s = Mirror().SyncSource(src, dst, "", true);
        Assert.True(s.ExtrasHeld);
        Assert.Equal(60, s.ExtraCount);
        Assert.Equal(1, s.Copied);   // the copying is done all the same
        Assert.Empty(s.TrashedPaths);
        Assert.True(World.Has(dst, "many/59.txt"));

        var yes = Mirror();
        yes.AllowMassTrash = true;
        s = yes.SyncSource(src, dst, "", true);
        Assert.False(s.ExtrasHeld);
        Assert.Single(s.TrashedPaths);   // the folder, as one entry
        Assert.False(World.Has(dst, "many"));
        Assert.True(World.Has(dst, "stay.txt"));
    }

    [Fact]
    public void A_few_extras_among_many_files_go_without_a_question()
    {
        using var w = new World(populate: false);
        var src = Path.Combine(w.Root, "Mac", "Big");
        var dst = Path.Combine(w.Root, "Drive", "Big");
        for (var i = 0; i < 120; i++) World.Put(src, $"f{i:000}.txt", "x");
        Mirror().SyncSource(src, dst, "", true);
        for (var i = 0; i < 55; i++) File.Delete(Path.Combine(src, $"f{i:000}.txt"));   // 55 of 120: under half
        var s = Mirror().SyncSource(src, dst, "", true);
        Assert.False(s.ExtrasHeld);
        Assert.Equal(55, s.TrashedPaths.Count);
    }

    [Fact]
    public async Task The_model_asks_once_and_the_users_yes_lets_the_extras_go()
    {
        using var w = new World(populate: false);
        World.Put(w.Src, "stay.txt", "stay");
        for (var i = 0; i < 60; i++) World.Put(w.Dst, $"many/{i:00}.txt", "m");
        var settings = new Settings { DestinationRoot = Path.Combine(w.Root, "Drive"), AutoSync = true, Ready = true };
        var folder = new Folder { Path = w.Src, Enabled = true, Mirror = true };
        settings.Folders.Add(folder);
        using var model = new SyncModel(settings) { SettleDelay = TimeSpan.FromMilliseconds(150) };
        var asked = new List<Stats>();
        model.MassTrashHeld += (f, s) => { lock (asked) asked.Add(s); };

        model.SyncFolder(folder);
        Assert.True(await model.WaitIdleAsync(TimeSpan.FromSeconds(15)));
        Assert.Single(asked);
        Assert.Equal(60, asked[0].ExtraCount);
        Assert.True(World.Has(w.Dst, "many/00.txt"));
        Assert.Contains(model.Log, l => l.Level == 2 && l.Text.Contains("60 files") && l.Text.Contains("only after you confirm"));
        var (title, text, confirm) = model.MassTrashQuestion(folder, asked[0]);
        Assert.Equal("Move 60 files of the copy of “Downloads” to the Trash?", title);
        Assert.Contains("60 files", text);
        Assert.Equal("Move to Trash", confirm);

        // A pass the app starts by itself does not ask again; one the user starts does.
        model.Start();
        Assert.True(await model.WaitIdleAsync(TimeSpan.FromSeconds(15)));
        Assert.Single(asked);
        Assert.True(World.Has(w.Dst, "many/00.txt"));
        model.SyncAll();
        Assert.True(await model.WaitIdleAsync(TimeSpan.FromSeconds(15)));
        Assert.Equal(2, asked.Count);
        Assert.True(World.Has(w.Dst, "many/00.txt"));

        model.TrashHeldExtras(folder);
        Assert.True(await model.WaitIdleAsync(TimeSpan.FromSeconds(15)));
        Assert.Equal(2, asked.Count);
        Assert.False(World.Has(w.Dst, "many"));
        Assert.True(World.Has(w.Dst, "stay.txt"));
    }
}

/// <summary>What is removed stays on its own volume: no copy onto the home disk, no failure for a folder, never deleted for good.</summary>
public class VolumeTrashTests
{
    [Fact]
    public void Another_volume_gets_its_own_trash_with_paths_relative_to_its_root()
    {
        using var w = new World(populate: false);
        var top = Path.Combine(w.Root, "volume");
        World.Put(top, "Backups/Мои файлы/a b.txt", "file");
        World.Put(top, "Backups/old cache/x.bin", "x");
        var file = Path.Combine(top, "Backups", "Мои файлы", "a b.txt");
        var folder = Path.Combine(top, "Backups", "old cache");

        var sentFile = Trash.SendToVolumeTrash(file, top, 1234);
        var sentFolder = Trash.SendToVolumeTrash(folder, top, 1234);

        var trash = Path.Combine(top, ".Trash-1234");
        Assert.Equal(Path.Combine(trash, "files", "a b.txt"), sentFile);
        Assert.Equal(Path.Combine(trash, "files", "old cache"), sentFolder);
        Assert.Equal("file", File.ReadAllText(sentFile));
        Assert.Equal("x", File.ReadAllText(Path.Combine(sentFolder, "x.bin")));
        Assert.False(File.Exists(file));
        Assert.False(Directory.Exists(folder));
        var info = File.ReadAllText(Path.Combine(trash, "info", "a b.txt.trashinfo"));
        Assert.StartsWith("[Trash Info]\nPath=Backups/%D0%9C%D0%BE%D0%B8%20%D1%84%D0%B0%D0%B9%D0%BB%D1%8B/a%20b.txt\nDeletionDate=", info);
        Assert.Contains("Path=Backups/old%20cache\n", File.ReadAllText(Path.Combine(trash, "info", "old cache.trashinfo")));
        Assert.False(Directory.Exists(Trash.FreedesktopFolder()));   // nothing went to the home trash

        // The same name again gets a free one.
        World.Put(top, "Backups/Мои файлы/a b.txt", "second");
        Assert.Equal(Path.Combine(trash, "files", "a b 2.txt"), Trash.SendToVolumeTrash(file, top, 1234));
        Assert.Equal("file", File.ReadAllText(sentFile));
    }

    [Fact]
    public void An_administrators_dot_trash_folder_is_used_when_it_is_set_up_right()
    {
        if (OperatingSystem.IsWindows()) return;
        using var w = new World(populate: false);
        var top = Path.Combine(w.Root, "volume");
        World.Put(top, "a.txt", "a");
        World.Put(top, "b.txt", "b");
        var shared = Path.Combine(top, ".Trash");
        Directory.CreateDirectory(shared);
        // Without the sticky bit it is not trusted.
        Assert.Equal(Path.Combine(top, ".Trash-77", "files", "a.txt"), Trash.SendToVolumeTrash(Path.Combine(top, "a.txt"), top, 77));
        File.SetUnixFileMode(shared, File.GetUnixFileMode(shared) | UnixFileMode.StickyBit);
        Assert.Equal(Path.Combine(shared, "77", "files", "b.txt"), Trash.SendToVolumeTrash(Path.Combine(top, "b.txt"), top, 77));
    }

    [Fact]
    public void The_apps_own_trash_folder_keeps_files_and_folders_under_free_names()
    {
        using var w = new World(populate: false);
        var top = Path.Combine(w.Root, "stick");
        var own = Path.Combine(top, Trash.OwnFolderName);
        World.Put(top, "Photos/1.jpg", "first");
        World.Put(top, "Photos/album/2.jpg", "two");
        Assert.Equal(Path.Combine(own, "1.jpg"), Trash.SendToFolder(Path.Combine(top, "Photos", "1.jpg"), own));
        Assert.Equal(Path.Combine(own, "album"), Trash.SendToFolder(Path.Combine(top, "Photos", "album"), own));
        World.Put(top, "Photos/1.jpg", "second");
        Assert.Equal(Path.Combine(own, "1 2.jpg"), Trash.SendToFolder(Path.Combine(top, "Photos", "1.jpg"), own));
        Assert.Equal("first", File.ReadAllText(Path.Combine(own, "1.jpg")));
        Assert.Equal("second", File.ReadAllText(Path.Combine(own, "1 2.jpg")));
        Assert.Equal("two", File.ReadAllText(Path.Combine(own, "album", "2.jpg")));
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(top, "Photos")));
    }

    [Fact]
    public void Trash_folders_are_never_copied_or_counted_as_extras()
    {
        var engine = new Engine();
        Assert.True(engine.IsExcludedName(".Trash-1000"));
        Assert.True(engine.IsExcludedName(Trash.OwnFolderName));
        Assert.False(engine.IsExcludedName("Trash-notes.txt"));
    }

    private static (int Code, string Output) Run(string file, params string[] arguments)
    {
        var info = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in arguments) info.ArgumentList.Add(a);
        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output);
    }

    /// <summary>The real thing, where it can be made without administrator rights: a disk image mounted as a second volume (macOS).</summary>
    [Fact]
    public void A_file_and_a_folder_on_a_second_real_volume_stay_on_it()
    {
        if (!OperatingSystem.IsMacOS()) return;
        using var w = new World(populate: false);
        var image = Path.Combine(w.Root, "second.dmg");
        var mount = Path.Combine(w.Root, "second");
        var made = Run("/usr/bin/hdiutil", "create", "-size", "8m", "-fs", "HFS+", "-volname", "DriveSyncTest", image);
        Assert.True(made.Code == 0, made.Output);
        Directory.CreateDirectory(mount);
        var attached = Run("/usr/bin/hdiutil", "attach", image, "-mountpoint", mount, "-nobrowse");
        Assert.True(attached.Code == 0, attached.Output);
        try
        {
            var top = Platform.MountPoint(mount);
            Assert.Equal(Platform.Canonical(mount), top);
            Assert.NotEqual(top, Platform.MountPoint(w.Root));
            World.Put(mount, "Backups/gone.txt", "file");
            World.Put(mount, "Backups/gone folder/in.txt", "inside");

            var sentFile = Trash.Send(Path.Combine(mount, "Backups", "gone.txt"));
            var sentFolder = Trash.Send(Path.Combine(mount, "Backups", "gone folder"));   // moving a folder to another volume used to fail

            Assert.StartsWith(Path.Combine(top, ".Trash-"), sentFile);
            Assert.StartsWith(Path.Combine(top, ".Trash-"), sentFolder);
            Assert.Equal("file", File.ReadAllText(sentFile));
            Assert.Equal("inside", File.ReadAllText(Path.Combine(sentFolder, "in.txt")));
            Assert.False(Directory.Exists(Trash.FreedesktopFolder()));
            var info = File.ReadAllText(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(sentFile)!)!, "info", "gone.txt.trashinfo"));
            Assert.Contains("\nPath=Backups/gone.txt\n", info);

            // And through the engine: a mirror onto that volume puts its extras into that volume's trash.
            var src = Path.Combine(w.Root, "Mac", "Docs");
            var dst = Path.Combine(mount, "Docs");
            World.Put(src, "a.txt", "a");
            World.Put(dst, "a.txt", "a");
            World.SetMTime(dst, "a.txt", World.MTime(src, "a.txt"));
            World.Put(dst, "extra/deep/x.txt", "x");
            var s = new Engine { ReserveBytes = 0, Mirror = true, TrashReplaced = true }.SyncSource(src, dst, "", true);
            Assert.Empty(s.Errors);
            Assert.Single(s.TrashedPaths);
            Assert.StartsWith(Path.Combine(top, ".Trash-"), s.TrashedPaths[0]);
            Assert.False(World.Has(dst, "extra"));
        }
        finally
        {
            Run("/usr/bin/hdiutil", "detach", mount, "-force");
        }
    }

    [Fact]
    public void The_home_volume_still_uses_the_home_trash()
    {
        if (OperatingSystem.IsWindows()) return;
        using var w = new World(populate: false);
        World.Put(w.Root, "here/a.txt", "a");
        var sent = Trash.Send(Path.Combine(w.Root, "here", "a.txt"));
        Assert.Equal(Path.Combine(Trash.FreedesktopFolder(), "files", "a.txt"), sent);
        Assert.Contains("\nPath=" + Path.Combine(w.Root, "here", "a.txt").Replace(" ", "%20") + "\n", File.ReadAllText(Path.Combine(Trash.FreedesktopFolder(), "info", "a.txt.trashinfo")));
    }
}
