using FilerApp.Core;
using Windows.Foundation;

namespace FilerApp.Views;
public sealed partial class PaneView
{
    private FileEntry? ListingMiddleTargetAt(Point point)
        => DropRowAt(point)?.Content is FileEntry { IsDirectory: true } folder ? folder : null;

    private void InitializeListingMiddleClick()
        => MiddleClick.AttachTarget(Files, point => ListingMiddleTargetAt(point),
            target => OpenMiddleFolderAsync((FileEntry)target), message => Error?.Invoke(message));

    private Task OpenMiddleFolderAsync(FileEntry folder) => NavigateAsync(folder.Path, true);
}
