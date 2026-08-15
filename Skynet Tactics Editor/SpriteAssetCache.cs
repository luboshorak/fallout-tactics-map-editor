using FTFormats.Mis;
using FTFormats.Spr;
using System.Collections.Concurrent;
using System.IO;
using System.IO.Compression;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Skynet_Tactics_Editor;

public sealed class SpriteAssetCache
{
    private readonly ConcurrentDictionary<string, SpriteVisual> _loaded =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, byte> _failed =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Lazy<IReadOnlyDictionary<string, SpriteArchiveEntry>> _archiveEntries;

    public SpriteAssetCache(string coreDirectory)
    {
        CoreDirectory = Path.GetFullPath(coreDirectory);
        _archiveEntries = new Lazy<IReadOnlyDictionary<string, SpriteArchiveEntry>>(
            BuildArchiveIndex,
            LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public string CoreDirectory { get; }

    public bool TryGet(string resourcePath, out SpriteVisual? visual)
    {
        return TryGet(resourcePath, 0, out visual);
    }

    public bool TryGet(string resourcePath, int direction, out SpriteVisual? visual)
    {
        return TryGet(resourcePath, direction, null, out visual);
    }

    public bool TryGet(
        string resourcePath,
        int direction,
        int? sequenceIndex,
        out SpriteVisual? visual)
    {
        string path = NormalizePath(resourcePath);
        return _loaded.TryGetValue(GetCacheKey(path, direction, sequenceIndex), out visual) ||
            _loaded.TryGetValue(GetCacheKey(path, direction, null), out visual) ||
            _loaded.TryGetValue(GetCacheKey(path, 0, sequenceIndex), out visual) ||
            _loaded.TryGetValue(GetCacheKey(path, 0, null), out visual);
    }

    public bool EnsureLoaded(string resourcePath, int direction)
    {
        return EnsureLoaded(resourcePath, direction, null);
    }

    public bool EnsureLoaded(string resourcePath, int direction, int? sequenceIndex)
    {
        string path = NormalizePath(resourcePath);

        if (path.Length == 0)
            return false;

        var request = new SpriteRequest(path, NormalizeDirection(direction), sequenceIndex);

        if (_loaded.ContainsKey(request.CacheKey))
            return true;

        if (_failed.ContainsKey(request.CacheKey))
            return false;

        return TryLoad(request);
    }

    public Task<SpriteLoadResult> PreloadAsync(
        IEnumerable<EntityInstance> entities,
        IProgress<SpriteLoadProgress>? progress,
        CancellationToken cancellationToken)
    {
        SpriteRequest[] paths = entities
            .Where(entity => !string.IsNullOrWhiteSpace(entity.SpritePath))
            .Select(entity => new SpriteRequest(
                NormalizePath(entity.SpritePath),
                NormalizeDirection(entity.Direction),
                GetSequenceIndex(entity)))
            .Distinct()
            .Where(request =>
                !_loaded.ContainsKey(request.CacheKey) &&
                !_failed.ContainsKey(request.CacheKey))
            .ToArray();

        return Task.Run(() => Load(paths, progress, cancellationToken), cancellationToken);
    }

    public Task<SpriteLoadResult> PreloadAsync(
        EntityFileInfo? entityFile,
        IProgress<SpriteLoadProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (entityFile is null)
            return Task.FromResult(new SpriteLoadResult(0, 0, _loaded.Count));

        IReadOnlyDictionary<int, int> directionByIndex = entityFile.Entities
            .ToDictionary(entity => entity.Index, entity => entity.Direction);
        IReadOnlyDictionary<int, int?> sequenceByIndex = entityFile.Entities
            .ToDictionary(entity => entity.Index, GetSequenceIndex);
        SpriteRequest[] requests = entityFile.Objects
            .Where(entity => !string.IsNullOrWhiteSpace(entity.SpritePath))
            .Select(entity => new SpriteRequest(
                NormalizePath(entity.SpritePath),
                directionByIndex.GetValueOrDefault(entity.Index, 0),
                sequenceByIndex.GetValueOrDefault(entity.Index)))
            .Distinct()
            .Where(request =>
                !_loaded.ContainsKey(request.CacheKey) &&
                !_failed.ContainsKey(request.CacheKey))
            .ToArray();

        return Task.Run(() => Load(requests, progress, cancellationToken), cancellationToken);
    }

    public Task<SpriteLoadResult> PreloadResourcesAsync(
        IEnumerable<string> resourcePaths,
        IProgress<SpriteLoadProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(resourcePaths);
        SpriteRequest[] requests = resourcePaths
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(path => new SpriteRequest(NormalizePath(path), 0, null))
            .Distinct()
            .Where(request =>
                !_loaded.ContainsKey(request.CacheKey) &&
                !_failed.ContainsKey(request.CacheKey))
            .ToArray();
        return Task.Run(() => Load(requests, progress, cancellationToken), cancellationToken);
    }

    private SpriteLoadResult Load(
        IReadOnlyList<SpriteRequest> paths,
        IProgress<SpriteLoadProgress>? progress,
        CancellationToken cancellationToken)
    {
        int loaded = 0;
        int failed = 0;

        for (int index = 0; index < paths.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SpriteRequest request = paths[index];

            if (TryLoad(request))
            {
                loaded++;
            }
            else
            {
                failed++;
            }

            progress?.Report(new SpriteLoadProgress(index + 1, paths.Count, loaded, failed));
        }

        return new SpriteLoadResult(loaded, failed, _loaded.Count);
    }

    private bool TryLoad(SpriteRequest request)
    {
        try
        {
            using Stream stream = OpenSprite(request.ResourcePath);
            SprFrame frame = SprFile.LoadPreview(
                stream,
                request.Direction,
                request.SequenceIndex);
            byte[] pixels = frame.BgraPixels.ToArray();
            BitmapSource bitmap = BitmapSource.Create(
                frame.Width,
                frame.Height,
                96,
                96,
                PixelFormats.Bgra32,
                null,
                pixels,
                checked(frame.Width * 4));
            bitmap.Freeze();
            _loaded[request.CacheKey] = new SpriteVisual(
                bitmap,
                frame.OffsetX,
                frame.OffsetY,
                frame.SizeX,
                frame.SizeY,
                frame.SizeZ,
                pixels);
            return true;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or InvalidDataException or
            MisFormatException or OverflowException)
        {
            _failed[request.CacheKey] = 0;
            return false;
        }
    }

    private Stream OpenSprite(string resourcePath)
    {
        string extractedPath = Path.Combine(
            CoreDirectory,
            resourcePath.Replace('/', Path.DirectorySeparatorChar));

        if (File.Exists(extractedPath))
            return File.OpenRead(extractedPath);

        string fileNameKey = "file:" + Path.GetFileName(resourcePath);
        string aliasKey = "alias:" + NormalizeSpriteName(resourcePath);

        if (!_archiveEntries.Value.TryGetValue(resourcePath, out SpriteArchiveEntry? location) &&
            !_archiveEntries.Value.TryGetValue(fileNameKey, out location) &&
            !_archiveEntries.Value.TryGetValue(aliasKey, out location))
        {
            throw new FileNotFoundException($"Sprite '{resourcePath}' was not found.");
        }

        using ZipArchive archive = ZipFile.OpenRead(location.ArchivePath);
        ZipArchiveEntry? entry = archive.GetEntry(location.EntryName) ??
            archive.Entries.FirstOrDefault(item =>
                item.FullName.Equals(location.EntryName, StringComparison.OrdinalIgnoreCase));

        if (entry is null)
            throw new FileNotFoundException($"Sprite '{resourcePath}' disappeared from its archive.");

        var copy = new MemoryStream(checked((int)entry.Length));

        using (Stream source = entry.Open())
            source.CopyTo(copy);

        copy.Position = 0;
        return copy;
    }

    private IReadOnlyDictionary<string, SpriteArchiveEntry> BuildArchiveIndex()
    {
        var result = new Dictionary<string, SpriteArchiveEntry>(StringComparer.OrdinalIgnoreCase);

        foreach (string archivePath in Directory.EnumerateFiles(
                     CoreDirectory,
                     "spr-*.bos",
                     SearchOption.TopDirectoryOnly))
        {
            using ZipArchive archive = ZipFile.OpenRead(archivePath);

            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                if (!entry.FullName.EndsWith(".spr", StringComparison.OrdinalIgnoreCase))
                    continue;

                string normalized = NormalizePath(entry.FullName);
                var location = new SpriteArchiveEntry(archivePath, entry.FullName);
                result.TryAdd(normalized, location);
                result.TryAdd("file:" + Path.GetFileName(normalized), location);
                result.TryAdd("alias:" + NormalizeSpriteName(normalized), location);
            }
        }

        return result;
    }

    private static string NormalizePath(string path)
    {
        return path.Replace('\\', '/').TrimStart('/');
    }

    private static int NormalizeDirection(int direction) => ((direction % 8) + 8) % 8;

    private static string GetCacheKey(
        string normalizedPath,
        int direction,
        int? sequenceIndex) =>
        $"{normalizedPath}|{NormalizeDirection(direction)}|{sequenceIndex?.ToString() ?? "default"}";

    private static int? GetSequenceIndex(EntityInstance entity) =>
        entity.ClassName is "Door" or "RotatingDoor"
            ? entity.ObjectInfo.GetInt32Property("sequenceIndex")
            : null;

    private static string NormalizeSpriteName(string path)
    {
        string name = Path.GetFileNameWithoutExtension(path)
            .Replace("Normal", string.Empty, StringComparison.OrdinalIgnoreCase);
        return new string(name.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
    }

    private sealed record SpriteArchiveEntry(string ArchivePath, string EntryName);

    private sealed record SpriteRequest(
        string ResourcePath,
        int Direction,
        int? SequenceIndex)
    {
        public string CacheKey => GetCacheKey(ResourcePath, Direction, SequenceIndex);
    }
}

public sealed record SpriteLoadProgress(int Processed, int Total, int Loaded, int Failed);

public sealed record SpriteLoadResult(int LoadedNow, int FailedNow, int CachedTotal);
