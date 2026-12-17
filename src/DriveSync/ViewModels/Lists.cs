using System.Windows.Media;

namespace DriveSync.ViewModels;

/// <summary>One line of a popup list: a group header with an optional button, or a file with a tag and a size.</summary>
public sealed class ListRowVm
{
    public bool IsHeader { get; init; }
    public bool IsFile => !IsHeader;
    public string Glyph { get; init; } = "";
    public Brush GlyphBrush { get; init; } = Brushes.Gray;
    public string Text { get; init; } = "";
    public string Detail { get; init; } = "";
    public string Tag { get; init; } = "";
    public Brush TagBg { get; init; } = Brushes.Transparent;
    public Brush TagFg { get; init; } = Brushes.Gray;
    public string Value { get; init; } = "";
    public string ButtonText { get; init; } = "";
    public Action? ButtonAction { get; init; }
    public bool HasTag => Tag.Length > 0;
    public bool HasValue => Value.Length > 0;
    public bool HasButton => ButtonAction is not null;
}

public sealed class ListButtonVm
{
    public string Text { get; init; } = "";
    public bool Primary { get; init; }
    public bool Enabled { get; init; } = true;
    public Action Action { get; init; } = () => { };
}

/// <summary>What a popup shows: a heading, a note, the rows and the buttons under them.</summary>
public sealed class ListVm
{
    public string Heading { get; init; } = "";
    public string Note { get; init; } = "";
    public bool HasNote => Note.Length > 0;
    public IReadOnlyList<ListRowVm> Rows { get; init; } = [];
    public IReadOnlyList<ListButtonVm> Buttons { get; init; } = [];
    /// <summary>Set by the window that shows the popup.</summary>
    public Action Close { get; set; } = () => { };
}

public sealed class LogVm
{
    public string Time { get; init; } = "";
    public string Text { get; init; } = "";
    public string Glyph { get; init; } = "";
    public Brush GlyphBrush { get; init; } = Brushes.Gray;
}
