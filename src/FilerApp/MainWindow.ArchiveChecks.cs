#if DEBUG
using System.IO.Compression;
using System.Text;
using FilerApp.Services;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace FilerApp;
public sealed partial class MainWindow
{
    private async Task RunArchiveChecksAsync()
    {
        var results = new List<string>();
        void Check(bool success, string message) { if (!success) throw new InvalidOperationException(message); results.Add("PASS " + message); }
        try
        {
            var root = Directory.CreateDirectory(Path.Combine(AppLog.DataDirectory, "archive-ui")).FullName;
            var folder = Directory.CreateDirectory(Path.Combine(root, "folder")).FullName;
            var archive = Path.Combine(root, "data.zip");
            using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
            using (var writer = new StreamWriter(zip.CreateEntry("展開.txt").Open(), Encoding.UTF8)) await writer.WriteAsync("archive payload");
            await LeftPane.NavigateAsync(root); await RightPane.NavigateAsync(root); SetActive(LeftPane);
            LeftPane.DebugSelectFile(folder);
            Check(BuildExtractMenuItem(LeftPane) == null, "ordinary folder has no archive extraction menu");
            LeftPane.DebugSelectFile(archive);
            var item = BuildExtractMenuItem(LeftPane)!;
            Check(item.Text == "ここに展開" && item.IsEnabled, "single selected ZIP offers enabled Extract here menu");
            async Task InvokeMenuAsync(MenuFlyoutItem entry, Func<bool> finished)
            {
                var menu = new MenuFlyout(); menu.Items.Add(entry); LeftPane.ShowFileContext(menu, new(80, 80));
                await Task.Delay(80);
                ((IInvokeProvider)new MenuFlyoutItemAutomationPeer(entry).GetPattern(PatternInterface.Invoke)).Invoke();
                var watch = System.Diagnostics.Stopwatch.StartNew();
                while ((operating || !finished()) && watch.Elapsed < TimeSpan.FromSeconds(15)) await Task.Delay(25);
                menu.Hide();
                if (operating || !finished()) throw new InvalidOperationException("Extraction menu did not finish");
            }
            var output = Path.Combine(root, "展開.txt");
            await InvokeMenuAsync(item, () => File.Exists(output));
            Check(File.Exists(archive) && await File.ReadAllTextAsync(output) == "archive payload" && operationResults.All(x => x.Succeeded), "real flyout invocation extracts beside ZIP, retains archive and records successful item results");
            await File.WriteAllTextAsync(output, "keep existing");
            debugCollisionResolver = (_, _) => Task.FromResult(new CollisionResolution(CollisionChoice.Skip));
            operationResults = [];
            LeftPane.DebugSelectFile(archive);
            await InvokeMenuAsync(BuildExtractMenuItem(LeftPane)!, () => operationResults.Count > 0);
            Check(await File.ReadAllTextAsync(output) == "keep existing" && operationResults.All(x => x.Result == "スキップ"), "extraction collision uses existing resolver and preserves a skipped file without reporting success");
            LeftPane.DebugSelectFile(archive); operating = true;
            Check(BuildExtractMenuItem(LeftPane)?.IsEnabled == false, "extraction menu is disabled while another file operation is active");
            operating = false;
            Check(!Directory.EnumerateDirectories(Path.Combine(AppLog.DataDirectory, "Temp", "Extraction")).Any(), "UI extraction removes its staging workspaces");
        }
        catch (Exception ex) { results.Add("FAIL " + ex); }
        finally
        {
            operating = false; debugCollisionResolver = null;
            await File.WriteAllLinesAsync(Path.Combine(AppLog.DataDirectory, "archive-check.txt"), results);
            closing = true; Close();
        }
    }
}
#endif
