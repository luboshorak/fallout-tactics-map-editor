using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Skynet_Tactics_Editor;

public partial class InventoryItemPickerWindow : Window
{
    private const string AllCategories = "All items";
    private readonly IReadOnlyList<InventoryCatalogEntry> _items;

    public InventoryItemPickerWindow(IReadOnlyList<InventoryCatalogEntry> items)
    {
        InitializeComponent();
        _items = items;
        CategoryBox.ItemsSource = new[] { AllCategories }
            .Concat(items.Select(item => item.Category).Distinct().OrderBy(value => value))
            .ToArray();
        CategoryBox.SelectedIndex = 0;
        ApplyFilter();
    }

    public InventoryCatalogEntry? SelectedEntry { get; private set; }

    public int SelectedPrice { get; private set; }

    private void Filter_Changed(object sender, EventArgs e)
    {
        if (ItemsList is not null)
            ApplyFilter();
    }

    private void ApplyFilter()
    {
        string search = SearchBox.Text.Trim();
        string category = CategoryBox.SelectedItem as string ?? AllCategories;
        InventoryCatalogEntry[] filtered = _items
            .Where(item => category == AllCategories || item.Category == category)
            .Where(item => search.Length == 0 ||
                item.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase) ||
                item.Description.Contains(search, StringComparison.CurrentCultureIgnoreCase))
            .ToArray();
        ItemsList.ItemsSource = filtered;
        CountText.Text = $"Found {filtered.Length:N0} items";
    }

    private void ItemsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        InventoryCatalogEntry? item = ItemsList.SelectedItem as InventoryCatalogEntry;
        PreviewImage.Source = item?.Thumbnail;
        PreviewName.Text = item?.Name ?? "Choose an item";
        PreviewDescription.Text = item?.Description ?? string.Empty;
        PriceBox.Text = item?.Price.ToString() ?? string.Empty;
        AddButton.IsEnabled = item is not null;
    }

    private void ItemsList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ItemsList.SelectedItem is InventoryCatalogEntry)
            AcceptSelection();
    }

    private void Add_Click(object sender, RoutedEventArgs e) => AcceptSelection();

    private void AcceptSelection()
    {
        if (ItemsList.SelectedItem is not InventoryCatalogEntry item)
            return;

        if (!int.TryParse(PriceBox.Text.Trim(), out int price) || price < 0)
        {
            MessageBox.Show(
                this,
                "Price must be a non-negative whole number.",
                "Invalid price",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            PriceBox.Focus();
            PriceBox.SelectAll();
            return;
        }

        SelectedEntry = item;
        SelectedPrice = price;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}

public sealed record InventoryCatalogEntry(
    int? SourceIndex,
    string? DefinitionPath,
    string CatalogKey,
    string Name,
    string Description,
    string Category,
    int Price,
    string SpritePath,
    ImageSource? Thumbnail);
