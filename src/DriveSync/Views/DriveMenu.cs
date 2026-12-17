using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using DriveSync.ViewModels;

namespace DriveSync.Views;

/// <summary>"Change Drive ▾": the connected drives with their free space, the earlier ones that are not connected, then "Other Folder…".</summary>
public static class DriveMenu
{
    public static void Show(AppVm vm, FrameworkElement anchor)
    {
        var owner = Window.GetWindow(anchor);
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
        menu.SetResourceReference(FrameworkElement.StyleProperty, "AppContextMenu");
        var root = vm.Model.Settings.DestinationRoot.TrimEnd('/', '\\');
        var drives = vm.Model.Drives();
        foreach (var d in drives)
        {
            var path = d.Path;
            var title = d.Mounted ? T.F("%@ — свободно %@", d.Name, T.Bytes(d.Free)) : T.F("%@ — не подключён", path);
            var item = new MenuItem
            {
                Header = title,
                Icon = new TextBlock { Text = d.Mounted ? "\uEDA2" : "\uE7BA", FontSize = 14 },
                IsChecked = root.Length > 0 && (string.Equals(root, path.TrimEnd('/', '\\'), StringComparison.OrdinalIgnoreCase)
                    || root.StartsWith(path.TrimEnd('/', '\\') + "\\", StringComparison.OrdinalIgnoreCase)),
            };
            ((TextBlock)item.Icon).SetResourceReference(FrameworkElement.StyleProperty, "Glyph");
            item.SetResourceReference(FrameworkElement.StyleProperty, "AppMenuItem");
            item.Click += (_, _) => { if (!string.Equals(path, vm.Model.Settings.DestinationRoot, StringComparison.OrdinalIgnoreCase)) vm.Model.SetDestination(path); };
            menu.Items.Add(item);
        }
        if (drives.Count == 0)
        {
            var none = new MenuItem { Header = T.L("Внешних дисков не видно"), IsEnabled = false };
            none.SetResourceReference(FrameworkElement.StyleProperty, "AppMenuItem");
            menu.Items.Add(none);
        }
        var sep = new Separator();
        sep.SetResourceReference(FrameworkElement.StyleProperty, "AppMenuSeparator");
        menu.Items.Add(sep);
        var other = new MenuItem { Header = T.L("Другая папка…") };
        other.SetResourceReference(FrameworkElement.StyleProperty, "AppMenuItem");
        other.Click += (_, _) => { if (owner is not null) vm.ChooseDestination(owner); };
        menu.Items.Add(other);
        menu.IsOpen = true;
    }
}
