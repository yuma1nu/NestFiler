using FilerApp.Services;
using FilerApp.Views;

namespace FilerApp;
public sealed partial class MainWindow
{
    private Microsoft.UI.Xaml.Controls.MenuFlyoutItem? BuildExtractMenuItem(PaneView pane)
    {
        if (pane.SelectedPaths.Length != 1 || pane.Selected is not { IsDirectory: false } entry || !ArchiveExtractionService.Supports(entry.Path)) return null;
        var archive = entry.Path;
        var item = new Microsoft.UI.Xaml.Controls.MenuFlyoutItem { Text = "ここに展開", IsEnabled = !operating && !deletePromptOpen };
        item.Click += async (_, _) => await ExtractArchiveHereAsync(pane, archive);
        return item;
    }
    private async Task ExtractArchiveHereAsync(PaneView pane, string archive)
    {
        if (operating || deletePromptOpen) { Status.Text = "別のファイル操作が終了してから展開してください。"; return; }
        var destination = Path.GetDirectoryName(Path.GetFullPath(archive))!;
        operating = true; operationCancellation = new();
        ArchiveWorkspace? workspace = null;
        try
        {
            SetActive(pane); Status.Text = "圧縮ファイルを展開中…（右クリック → ファイル操作を中断でキャンセルできます）";
            var token = operationCancellation.Token;
            var progress = new Progress<string>(message => Status.Text = message);
            workspace = await new ArchiveExtractionService().ExtractAsync(archive, Path.Combine(AppLog.DataDirectory, "Temp", "Extraction"), token, progress);
            var service = new FileOperationService();
            var results = await service.ExecuteAsync(FileAction.Move, workspace.Items, destination,
                WinRT.Interop.WindowNative.GetWindowHandle(this), token, progress, ResolveCollisionAsync);
            operationResults = results.Select(result => result with
            {
                Path = Path.GetFileName(archive) + " / " + Path.GetRelativePath(workspace.DirectoryPath, result.Path)
            }).ToList();
            string refreshWarning = "";
            try { await Task.WhenAll(LeftPane.RefreshAfterOperationAsync(), RightPane.RefreshAfterOperationAsync()); }
            catch (Exception ex) { AppLog.Error("Extraction refresh: " + ex); refreshWarning = " 一覧を更新できませんでした。"; }
            Status.Text = workspace.Items.Length == 0 ? "空の圧縮ファイルでした。" :
                $"展開終了: 成功 {operationResults.Count(x => x.Succeeded)} 件 / その他 {operationResults.Count(x => !x.Succeeded)} 件。右クリック → ファイル操作の結果で確認できます。" + refreshWarning;
        }
        catch (OperationCanceledException)
        {
            operationResults = [new(archive, "中断（展開をキャンセルしました）")];
            Status.Text = "展開を中断しました。元の圧縮ファイルは保持されています。";
        }
        catch (Exception ex)
        {
            operationResults = [new(archive, "失敗: " + ex.Message)];
            ShowError("展開できません: " + ex.Message);
        }
        finally
        {
            if (workspace != null)
            {
                try { await workspace.DisposeAsync(); }
                catch (Exception ex) { AppLog.Error("Extraction cleanup: " + ex); Status.Text += " 一時ファイルを削除できませんでした。"; }
            }
            operating = false; operationCancellation.Dispose(); operationCancellation = null;
        }
    }
}
