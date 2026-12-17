namespace DriveSync.Core;

/// <summary>One file the drive has that this computer lacks (Newer = false) or has older (Newer = true).</summary>
/// <remarks>In a pass's planned items, Newer means "the target has the file"; TargetNewer: and its version is newer (more than 2 s);
/// TargetSize: the target's size (0 when it has none).</remarks>
public sealed record DriveItem(string Path, long Size, bool Newer, bool TargetNewer = false, long TargetSize = 0);

public sealed class Folder
{
    /// <summary>Absolute source path.</summary>
    public string Path { get; set; } = "";
    public bool Enabled { get; set; }
    /// <summary>Added by hand (not one of the home folders): it can be removed from the list.</summary>
    public bool Custom { get; set; }
    /// <summary>Where it lands, relative to the drive's root (e.g. "AppData/Roaming/Photo Organizer", '/' separated); empty: the root plus the folder's own name.
    /// Relative, so it follows the folder to another drive.</summary>
    public string Destination { get; set; } = "";
    /// <summary>The drive's copy is made the same as this computer's: files this computer lacks, and drive versions that differ, go to the trash.</summary>
    public bool Mirror { get; set; }
    /// <summary>With Mirror: the other way round — the folder on the drive is the one worked in, and this computer's copy is kept like it
    /// (JSON "mirrorFrom": "drive"; "mac" otherwise).</summary>
    public bool MirrorFromDrive { get; set; }
    public DateTime? LastSync { get; set; }
    public long LastCopied { get; set; }
    public long LastErrors { get; set; }
    public long DriveNewerCount { get; set; }
    public long DriveNewerBytes { get; set; }
    /// <summary>At most 200.</summary>
    public IReadOnlyList<DriveItem> DriveNewerItems { get; set; } = [];
    /// <summary>What went wrong in the last pass, at most 50 lines.</summary>
    public IReadOnlyList<string> LastErrorList { get; set; } = [];

    public string Name => System.IO.Path.GetFileName(Path.TrimEnd('/', '\\')) is { Length: > 0 } n ? n : Path;
}
