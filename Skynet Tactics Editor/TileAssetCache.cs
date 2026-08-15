using FTFormats.Mis;
using FTFormats.Til;
using System.Collections.Concurrent;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Skynet_Tactics_Editor;

public sealed class TileAssetCache
{
    private readonly ConcurrentDictionary<string, TileVisual> _loaded =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<string, byte> _failed =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly Lazy<IReadOnlyDictionary<string, string>> _filesByName;

    public TileAssetCache(string tilesRoot)
    {
        TilesRoot = Path.GetFullPath(tilesRoot);
        _filesByName = new Lazy<IReadOnlyDictionary<string, string>>(
            BuildFileNameIndex,
            LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public string TilesRoot { get; }

    public bool TryGet(string resourcePath, out TileVisual? visual)
    {
        return _loaded.TryGetValue(NormalizeResourcePath(resourcePath), out visual);
    }

    public Task<TileLoadResult> PreloadAsync(
        IEnumerable<TilePrototype> prototypes,
        IProgress<TileLoadProgress>? progress,
        CancellationToken cancellationToken)
    {
        string[] paths = prototypes
            .Select(prototype => NormalizeResourcePath(prototype.Path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(path => !_loaded.ContainsKey(path) && !_failed.ContainsKey(path))
            .ToArray();

        return Task.Run(() => Load(paths, progress, cancellationToken), cancellationToken);
    }

    private TileLoadResult Load(
        IReadOnlyList<string> paths,
        IProgress<TileLoadProgress>? progress,
        CancellationToken cancellationToken)
    {
        int loaded = 0;
        int failed = 0;

        for (int index = 0; index < paths.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string resourcePath = paths[index];

            try
            {
                string fullPath = ResolveFullPath(resourcePath);
                TilFile tile = TilFile.Load(fullPath);
                TilFrame frame = tile.FirstFrame;
                byte[] pixels = frame.BgraPixels.ToArray();
                MakeColorKeyTransparent(pixels);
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

                _loaded[resourcePath] = new TileVisual(
                    bitmap,
                    frame.OffsetX,
                    frame.OffsetY,
                    pixels);
                loaded++;
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException or OverflowException)
            {
                _failed[resourcePath] = 0;
                failed++;
            }

            if ((index + 1) % 25 == 0 || index + 1 == paths.Count)
                progress?.Report(new TileLoadProgress(index + 1, paths.Count, loaded, failed));
        }

        return new TileLoadResult(loaded, failed, _loaded.Count);
    }

    private static void MakeColorKeyTransparent(byte[] pixels)
    {
        for (int offset = 0; offset + 3 < pixels.Length; offset += 4)
        {
            byte blue = pixels[offset];
            byte green = pixels[offset + 1];
            byte red = pixels[offset + 2];

            if (blue >= 100 && green <= 75 && red >= 175)
                pixels[offset + 3] = 0;
        }
    }

    private static string NormalizeResourcePath(string path)
    {
        return path.Replace('\\', '/').TrimStart('/');
    }

    private string ResolveFullPath(string resourcePath)
    {
        string exactPath = Path.Combine(
            TilesRoot,
            resourcePath.Replace('/', Path.DirectorySeparatorChar));

        if (File.Exists(exactPath))
            return exactPath;

        string fileName = Path.GetFileName(resourcePath);

        if (_filesByName.Value.TryGetValue(fileName, out string? indexedPath))
            return indexedPath;

        throw new FileNotFoundException(
            $"Tile asset '{resourcePath}' was not found below '{TilesRoot}'.",
            exactPath);
    }

    private IReadOnlyDictionary<string, string> BuildFileNameIndex()
    {
        var index = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (string path in Directory.EnumerateFiles(TilesRoot, "*.til", SearchOption.AllDirectories))
            index.TryAdd(Path.GetFileName(path), path);

        return index;
    }
}

public sealed record TileLoadProgress(int Processed, int Total, int Loaded, int Failed);

public sealed record TileLoadResult(int LoadedNow, int FailedNow, int CachedTotal);
