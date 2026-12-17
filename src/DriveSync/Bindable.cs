using System.ComponentModel;

namespace DriveSync;

/// <summary>A view model that tells the view to read everything again (one notification with no name).</summary>
public abstract class Bindable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Raise() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
}
