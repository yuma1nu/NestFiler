#if DEBUG
namespace FilerApp.Views;
public sealed partial class PaneView
{
    internal async Task DebugCheckListedMiddleAsync(string origin, string folder, string file, List<string> results)
    {
        await NavigateAsync(origin);
        foreach (var mode in Enum.GetValues<Core.FileViewMode>())
        {
            SetDisplayMode(mode); await Task.Delay(60);
            var original = Current!; int count = Models.Count;
            var entry = original.Entries.Single(x => x.Path == folder);
            Files.ScrollIntoView(entry); Files.UpdateLayout();
            var row = (Microsoft.UI.Xaml.Controls.ListViewItem)Files.ContainerFromItem(entry);
            var point = row.TransformToVisual(Files).TransformPoint(new Windows.Foundation.Point(row.ActualWidth - 2, row.ActualHeight / 2));
            var target = ListingMiddleTargetAt(point);
            if (target != entry) throw new InvalidOperationException("Middle-click hit test missed folder row whitespace");
            await OpenMiddleFolderAsync(target);
            if (Models.Count != count + 1 || Current?.Path != folder || original.Path != origin || !Models.Contains(original))
                throw new InvalidOperationException("Listed folder did not open in a separate tab");
            CloseCurrent(); Tabs.SelectedItem = original;
            results.Add($"PASS {PaneLabel.Text} {mode}: middle-click target on folder row whitespace opens a new tab and retains the original folder");
        }
        SetDisplayMode(Core.FileViewMode.Details); await Task.Delay(50);
        var item = Current!.Entries.Single(x => x.Path == file);
        Files.ScrollIntoView(item); Files.UpdateLayout();
        var fileRow = (Microsoft.UI.Xaml.Controls.ListViewItem)Files.ContainerFromItem(item);
        var filePoint = fileRow.TransformToVisual(Files).TransformPoint(new Windows.Foundation.Point(8, fileRow.ActualHeight / 2));
        if (ListingMiddleTargetAt(filePoint) != null || ListingMiddleTargetAt(new(-1, -1)) != null)
            throw new InvalidOperationException("Non-folder middle click became an open-folder target");
        results.Add($"PASS {PaneLabel.Text}: file rows and background are excluded from middle-click folder opening");
    }
    internal void DebugCloseBackgroundTab() => CloseModel(Models.First(x => x != Current));
    internal async Task DebugCheckMiddleCloseAsync(List<string> results)
    {
        var selected = Current; var count = Models.Count;
        var background = Models.First(x => x != selected); var index = Models.IndexOf(background); var path = background.Path;
        CloseModel(background); CloseModel(background); // A duplicate native request must be harmless.
        if (Models.Count != count - 1 || Current != selected) throw new InvalidOperationException("Close request removed the selected tab or closed twice");
        results.Add("PASS background tab close keeps selected tab and ignores duplicate requests");
        await RestoreClosedTabAsync();
        if (Models.Count != count || Models.IndexOf(Current!) != index || Current!.Path != path) throw new InvalidOperationException("Closed tab did not restore at its original index/path");
        results.Add("PASS closed-tab restoration retains original index and path");
        while (Models.Count > 1) CloseModel(Models.First(x => x != Current));
        var last = Current; int historyCount = closedTabs.Count;
        CloseModel(last!);
        if (Models.Count != 1 || Current != last || closedTabs.Count != historyCount) throw new InvalidOperationException("Last tab was closed or added to restore history");
        results.Add("PASS closing last tab keeps pane usable and does not create false restore history");
    }
}
#endif
