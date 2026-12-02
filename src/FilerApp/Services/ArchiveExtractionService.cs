using System.Formats.Tar;
using System.IO.Compression;
using System.Text;

namespace FilerApp.Services;

// Decode into an isolated workspace first. Final placement uses the normal
// Shell operation service and its existing collision/cancellation handling.
public sealed class ArchiveExtractionService(int maxEntries = 100_000, long maxBytes = 20L * 1024 * 1024 * 1024)
{
    public static bool Supports(string path) => new[] { ".zip", ".tar", ".tar.gz", ".tgz", ".gz" }
        .Any(extension => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase));

    public Task<ArchiveWorkspace> ExtractAsync(string archivePath, string temporaryRoot, CancellationToken token, IProgress<string>? progress = null)
        => Task.Run(async () =>
        {
            if (!Supports(archivePath)) throw new NotSupportedException("この圧縮形式には対応していません。");
            if (maxEntries <= 0 || maxBytes <= 0) throw new ArgumentOutOfRangeException(nameof(maxEntries));
            token.ThrowIfCancellationRequested();
            var workspace = new ArchiveWorkspace(temporaryRoot);
            try
            {
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                long written = 0; int entries = 0;
                var progressClock = System.Diagnostics.Stopwatch.StartNew();
                void Report(string name)
                {
                    if (entries != 1 && progressClock.ElapsedMilliseconds < 100) return;
                    progress?.Report("展開中: " + name); progressClock.Restart();
                }
                var buffer = new byte[128 * 1024];
                string Destination(string name)
                {
                    token.ThrowIfCancellationRequested();
                    if (++entries > maxEntries) throw new InvalidDataException($"展開する項目数が上限（{maxEntries:N0}件）を超えています。");
                    var parts = name.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
                    if (name.StartsWith('/') || name.StartsWith('\\') || parts.Any(part => part == ".." ||
                        part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || part.EndsWith(' ') || part != "." && part.EndsWith('.') || Reserved(part)))
                        throw new InvalidDataException("安全に展開できないパスが含まれています: " + name);
                    parts = parts.Where(part => part != ".").ToArray();
                    var path = Path.GetFullPath(Path.Combine([workspace.DirectoryPath, .. parts]));
                    if (path != workspace.DirectoryPath && !path.StartsWith(workspace.DirectoryPath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("展開先の外を指す項目が含まれています。");
                    return path;
                }
                async Task WriteFileAsync(string path, Stream input, long? declaredLength, DateTime? modified = null)
                {
                    if (declaredLength is { } length && (length < 0 || length > maxBytes - written)) throw new InvalidDataException("展開後の合計サイズが上限を超えています。");
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    long before = written;
                    await using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, buffer.Length, FileOptions.Asynchronous))
                    {
                        int read;
                        while ((read = await input.ReadAsync(buffer, token)) != 0)
                        {
                            token.ThrowIfCancellationRequested();
                            if (read > maxBytes - written) throw new InvalidDataException("展開後の合計サイズが上限を超えています。");
                            await output.WriteAsync(buffer.AsMemory(0, read), token); written += read;
                        }
                    }
                    if (declaredLength is { } expected && written - before != expected) throw new InvalidDataException("展開データのサイズが圧縮ファイル内の記録と一致しません。");
                    if (modified is { } time) File.SetLastWriteTimeUtc(path, time);
                }
                await using var file = new FileStream(archivePath, FileMode.Open, FileAccess.Read, FileShare.Read, buffer.Length, FileOptions.Asynchronous);
                if (archivePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    // The ZIP UTF-8 flag takes precedence. Unflagged legacy
                    // Windows ZIP names use CP932; no automatic guessing.
                    using var zip = new ZipArchive(file, ZipArchiveMode.Read, true, Encoding.GetEncoding(932, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback));
                    if (zip.Entries.Count > maxEntries) throw new InvalidDataException("圧縮ファイル内の項目が多すぎます。");
                    foreach (var entry in zip.Entries)
                    {
                        var kind = (entry.ExternalAttributes >> 16) & 0xF000;
                        if (kind is not (0 or 0x8000 or 0x4000) || (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0)
                            throw new InvalidDataException("リンクや特殊ファイルを含むZIPには対応していません。");
                        var path = Destination(entry.FullName); Report(entry.FullName);
                        if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
                        {
                            if (entry.Length != 0) throw new InvalidDataException("フォルダ項目にデータが含まれています。");
                            Directory.CreateDirectory(path);
                        }
                        else { using var input = entry.Open(); await WriteFileAsync(path, input, entry.Length, entry.LastWriteTime.UtcDateTime); }
                    }
                }
                else
                {
                    bool compressed = archivePath.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) || archivePath.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase);
                    using var gzip = compressed ? new GZipStream(file, CompressionMode.Decompress, true) : null;
                    Stream input = gzip is null ? file : gzip;
                    if (archivePath.EndsWith(".tar", StringComparison.OrdinalIgnoreCase) || archivePath.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase) || archivePath.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase))
                    {
                        using var tar = new TarReader(input, true);
                        while (await tar.GetNextEntryAsync(false, token) is { } entry)
                        {
                            var path = Destination(entry.Name); Report(entry.Name);
                            if (entry.EntryType == TarEntryType.Directory)
                            {
                                if (entry.Length != 0) throw new InvalidDataException("フォルダ項目にデータが含まれています。");
                                Directory.CreateDirectory(path);
                            }
                            else if (entry.EntryType is TarEntryType.RegularFile or TarEntryType.V7RegularFile or TarEntryType.ContiguousFile)
                                await WriteFileAsync(path, entry.DataStream ?? Stream.Null, entry.Length, entry.ModificationTime.UtcDateTime);
                            else throw new InvalidDataException("リンクや特殊ファイルを含むTARには対応していません。");
                        }
                    }
                    else
                    {
                        var name = Path.GetFileNameWithoutExtension(archivePath);
                        await WriteFileAsync(Destination(name), input, null);
                    }
                }
                token.ThrowIfCancellationRequested();
                workspace.Items = Directory.GetFileSystemEntries(workspace.DirectoryPath);
                return workspace;
            }
            catch { await workspace.DisposeAsync(); throw; }
        }, token);

    private static bool Reserved(string name)
    {
        var stem = name.Split('.')[0].TrimEnd(' ', '.').ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" || stem.Length == 4 &&
            (stem.StartsWith("COM") || stem.StartsWith("LPT")) && (stem[3] is >= '1' and <= '9' or '¹' or '²' or '³');
    }
}

public sealed class ArchiveWorkspace : IAsyncDisposable
{
    private readonly string parent;
    public string DirectoryPath { get; }
    public string[] Items { get; internal set; } = [];
    internal ArchiveWorkspace(string temporaryRoot)
    {
        parent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(temporaryRoot));
        Directory.CreateDirectory(parent);
        DirectoryPath = Path.Combine(parent, "NestFiler-extract-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(DirectoryPath);
    }
    public ValueTask DisposeAsync() => new(Task.Run(() =>
    {
        if (!string.Equals(Path.GetDirectoryName(Path.GetFullPath(DirectoryPath)), parent, StringComparison.OrdinalIgnoreCase) ||
            !Path.GetFileName(DirectoryPath).StartsWith("NestFiler-extract-", StringComparison.Ordinal)) throw new IOException("一時領域のパスが不正です。");
        if (Directory.Exists(DirectoryPath)) Directory.Delete(DirectoryPath, true);
    }));
}
