using FTFormats.Mis;
using System.IO;
using System.Windows;
using System.Windows.Media;

namespace Skynet_Tactics_Editor;

public sealed class EntityCatalogItem : ICatalogItem
{
    public EntityCatalogItem(
        EntityInstance sourceEntity,
        SpriteVisual? visual,
        string? displayName = null)
    {
        SourceEntity = sourceEntity;
        Name = !string.IsNullOrWhiteSpace(displayName)
            ? displayName
            : !string.IsNullOrWhiteSpace(sourceEntity.DisplayName)
                ? sourceEntity.DisplayName
            : Path.GetFileNameWithoutExtension(sourceEntity.EntityPath).Replace('_', ' ');
        Thumbnail = visual?.Image ?? CreatePersonIcon();
        Category = sourceEntity.ClassName is "Actor" or "Vehicle"
            ? TileCategories.Characters
            : TileCategories.Objects;
    }

    public EntityInstance SourceEntity { get; }

    public ImageSource Thumbnail { get; }

    public string Name { get; }

    public string Category { get; }

    private static ImageSource CreatePersonIcon()
    {
        var fill = new SolidColorBrush(Color.FromRgb(86, 177, 105));
        var outline = new Pen(new SolidColorBrush(Color.FromRgb(28, 38, 30)), 2);
        fill.Freeze();
        outline.Freeze();
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(
            fill,
            outline,
            new EllipseGeometry(new Point(32, 18), 10, 10)));
        group.Children.Add(new GeometryDrawing(
            fill,
            outline,
            new RectangleGeometry(new Rect(18, 30, 28, 28), 9, 9)));
        group.Freeze();
        var image = new DrawingImage(group);
        image.Freeze();
        return image;
    }
}
