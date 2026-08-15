using FTFormats.Mis;
using System.IO;
using System.Windows.Media;

namespace Skynet_Tactics_Editor;

public interface ICatalogItem
{
    ImageSource Thumbnail { get; }

    string Name { get; }

    string Category { get; }
}

public sealed class TileCatalogItem : ICatalogItem
{
    public TileCatalogItem(TilePrototype prototype, TileVisual visual)
    {
        Prototype = prototype;
        Thumbnail = visual.Image;
        Name = MakeFriendlyName(prototype.Path);
        Category = TileCategories.GetCategory(prototype.Path);
    }

    public TilePrototype Prototype { get; }

    public ImageSource Thumbnail { get; }

    public string Name { get; }

    public string Category { get; }

    private static string MakeFriendlyName(string path)
    {
        string name = Path.GetFileNameWithoutExtension(path).Replace('_', ' ');
        return string.Join(' ', name.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}

internal static class TileCategories
{
    public const string All = "All";
    public const string Floors = "Floors";
    public const string Walls = "Walls";
    public const string Objects = "Objects";
    public const string Characters = "Characters";
    public const string Roofs = "Roofs";
    public const string Other = "Other";

    public static string GetCategory(string path)
    {
        if (path.Contains("floor", StringComparison.OrdinalIgnoreCase))
            return Floors;

        if (path.Contains("wall", StringComparison.OrdinalIgnoreCase) ||
            path.Contains("cap", StringComparison.OrdinalIgnoreCase))
        {
            return Walls;
        }

        if (path.Contains("roof", StringComparison.OrdinalIgnoreCase))
            return Roofs;

        if (path.Contains("object", StringComparison.OrdinalIgnoreCase) ||
            path.Contains("furniture", StringComparison.OrdinalIgnoreCase) ||
            path.Contains("scenery", StringComparison.OrdinalIgnoreCase))
        {
            return Objects;
        }

        return Other;
    }

    public static bool UsesStructuralGrid(string path)
    {
        string category = GetCategory(path);
        return category is Floors or Walls or Roofs;
    }
}
