using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using FilerApp.Services;

internal static class ArchiveChecks
{
    internal static async Task RunAsync(string root, Action<bool, string> check)
    {
        var home = Directory.CreateDirectory(Path.Combine(root, "archives")).FullName;
        var temporary = Directory.CreateDirectory(Path.Combine(home, "temporary")).FullName;
        var destination = Directory.CreateDirectory(Path.Combine(home, "destination")).FullName;
        async Task<string> Zip(string name, (string Name, string Content)[] entries, Encoding? encoding = null, bool symlink = false)
        {
            var path = Path.Combine(home, name);
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create, encoding ?? Encoding.UTF8);
            foreach (var item in entries)
            {
                var entry = zip.CreateEntry(item.Name);
                if (symlink) entry.ExternalAttributes = unchecked((int)0xA1FF0000);
                if (!item.Name.EndsWith('/') || item.Content.Length > 0) { using var stream = entry.Open(); await stream.WriteAsync(Encoding.UTF8.GetBytes(item.Content)); }
            }
            return path;
        }
        async Task Reject(string path, string label, ArchiveExtractionService? service = null, CancellationToken token = default)
        {
            bool rejected = false;
            try { await using var unexpected = await (service ?? new()).ExtractAsync(path, temporary, token); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or OperationCanceledException or NotSupportedException) { rejected = true; }
            check(rejected && !Directory.EnumerateDirectories(temporary).Any(), label + "・一時領域を残さない");
        }
        check(ArchiveExtractionService.Supports("REPORT.ZIP") && ArchiveExtractionService.Supports("data.TAR.GZ") && !ArchiveExtractionService.Supports("notes.txt") && !ArchiveExtractionService.Supports("data.rar"), "展開メニューの対象形式を判別");
        var source = await Zip("data.zip", [("測定/結果.csv", "x,y\n1,2"), ("空フォルダ/", ""), ("README.md", "new")]);
        string staging;
        await using (var workspace = await new ArchiveExtractionService().ExtractAsync(source, temporary, default))
        {
            staging = workspace.DirectoryPath;
            check(await File.ReadAllTextAsync(Path.Combine(staging, "測定", "結果.csv")) == "x,y\n1,2" && Directory.Exists(Path.Combine(staging, "空フォルダ")), "UTF-8 ZIPの日本語名・入れ子・空フォルダを展開");
            await File.WriteAllTextAsync(Path.Combine(destination, "README.md"), "original");
            var service = new FileOperationService { SuppressErrorDialogsForChecks = true };
            var results = await service.ExecuteAsync(FileAction.Move, workspace.Items, destination, 0, default,
                resolveCollision: (_, _) => Task.FromResult(new CollisionResolution(CollisionChoice.KeepBoth)));
            check(results.Count > 0 && results.All(x => x.Succeeded) && await File.ReadAllTextAsync(Path.Combine(destination, "README.md")) == "original" && await File.ReadAllTextAsync(Path.Combine(destination, "README (1).md")) == "new", "展開した内容を同じ階層へ配置・同名は両方残す・既存ファイル保持");
        }
        check(File.Exists(source) && !Directory.Exists(staging), "元の圧縮ファイルを保持し一時領域だけを削除");
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var legacy = await Zip("legacy.zip", [("日本語.txt", "legacy")], Encoding.GetEncoding(932));
        await using (var workspace = await new ArchiveExtractionService().ExtractAsync(legacy, temporary, default))
            check(await File.ReadAllTextAsync(Path.Combine(workspace.DirectoryPath, "日本語.txt")) == "legacy", "UTF-8フラグのないCP932 ZIP名を展開");
        foreach (var name in new[] { "../outside.txt", "nested/../../outside.txt", "..\\outside.txt", "/absolute.txt", "C:/absolute.txt", "file.txt:stream", "CON.txt", "nested/trailing. " })
            await Reject(await Zip("bad-" + Guid.NewGuid().ToString("N") + ".zip", [(name, "bad")]), "危険なアーカイブパスを拒否: " + name);
        await Reject(await Zip("link.zip", [("link", "../outside")], symlink: true), "ZIPのシンボリックリンクを拒否");
        await Reject(await Zip("duplicate.zip", [("same.txt", "one"), ("same.txt", "two")]), "ZIP内の重複ファイルを無断上書きしない");
        await Reject(await Zip("directory-data.zip", [("folder/", "unexpected data")]), "フォルダ項目に格納された不正データを拒否");
        await Reject(source, "展開項目数の上限", new ArchiveExtractionService(maxEntries: 1));
        await Reject(source, "展開容量の上限", new ArchiveExtractionService(maxBytes: 3));
        var broken = Path.Combine(home, "broken.zip"); await File.WriteAllTextAsync(broken, "invalid ZIP");
        await Reject(broken, "壊れたZIPを成功扱いしない");
        await Reject(source, "開始前キャンセル", token: new CancellationToken(true));
        using (var cancellation = new CancellationTokenSource())
        {
            bool cancelled = false;
            try { await using var unused = await new ArchiveExtractionService().ExtractAsync(source, temporary, cancellation.Token, new CancelProgress(cancellation)); }
            catch (OperationCanceledException) { cancelled = true; }
            check(cancelled && !Directory.EnumerateDirectories(temporary).Any(), "展開途中のキャンセルで一時ファイルを片付ける");
        }
        var tarPath = Path.Combine(home, "bundle.tar");
        using (var stream = File.Create(tarPath))
        using (var writer = new TarWriter(stream))
        {
            writer.WriteEntry(new PaxTarEntry(TarEntryType.Directory, "資料/"));
            using var data = new MemoryStream(Encoding.UTF8.GetBytes("tar-content"));
            writer.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, "資料/data.txt") { DataStream = data });
        }
        foreach (var extension in new[] { ".tar", ".tar.gz", ".tgz" })
        {
            var path = Path.Combine(home, "bundle" + extension);
            if (extension != ".tar")
            {
                using var output = File.Create(path); using var gzip = new GZipStream(output, CompressionLevel.Fastest);
                await gzip.WriteAsync(await File.ReadAllBytesAsync(tarPath));
            }
            await using var workspace = await new ArchiveExtractionService().ExtractAsync(path, temporary, default);
            check(await File.ReadAllTextAsync(Path.Combine(workspace.DirectoryPath, "資料", "data.txt")) == "tar-content", extension + " の内容を展開");
        }
        var gzipPath = Path.Combine(home, "plain.txt.gz");
        using (var output = File.Create(gzipPath))
        using (var gzip = new GZipStream(output, CompressionLevel.Fastest)) await gzip.WriteAsync(Encoding.UTF8.GetBytes("gzip-content"));
        await using (var workspace = await new ArchiveExtractionService().ExtractAsync(gzipPath, temporary, default))
            check(await File.ReadAllTextAsync(Path.Combine(workspace.DirectoryPath, "plain.txt")) == "gzip-content", "単体GZを元のファイル名で展開");
        var linkTar = Path.Combine(home, "link.tar");
        using (var output = File.Create(linkTar))
        using (var writer = new TarWriter(output)) writer.WriteEntry(new PaxTarEntry(TarEntryType.SymbolicLink, "link") { LinkName = "../outside" });
        await Reject(linkTar, "TARのリンクを拒否");
        check(await File.ReadAllTextAsync(Path.Combine(destination, "README.md")) == "original" && !File.Exists(Path.Combine(home, "outside.txt")), "不正アーカイブの検証後も既存ファイルと展開先外を保護");
    }
    private sealed class CancelProgress(CancellationTokenSource cancellation) : IProgress<string>
    { public void Report(string _) => cancellation.Cancel(); }
}
