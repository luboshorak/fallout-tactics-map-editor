using FTFormats.Ent;
using Microsoft.Win32;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace Skynet_Tactics_Editor;

public partial class EntDefinitionWindow : Window
{
    private readonly EntDefinition _definition;
    private readonly List<PropertyRow> _rows;

    public EntDefinitionWindow(string path)
    {
        InitializeComponent();
        _definition = EntDefinition.Load(path);
        _rows = _definition.EditableProperties.Select(property => new PropertyRow(property)).ToList();
        SourcePathBox.Text = path;
        DefinitionSummaryText.Text =
            $"{_definition.ClassName} • {_rows.Count:N0} safely editable primitive properties. " +
            "Unknown binary blocks are preserved byte-for-byte.";
        PropertiesGrid.ItemsSource = _rows;
    }

    public string? SavedPath { get; private set; }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (PropertiesGrid is null || _rows is null || SearchBox is null)
            return;

        string query = SearchBox.Text.Trim();
        PropertiesGrid.ItemsSource = query.Length == 0
            ? _rows
            : _rows.Where(row =>
                    row.Path.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                    row.TypeName.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                    row.Value.Contains(query, StringComparison.CurrentCultureIgnoreCase))
                .ToArray();
    }

    private void SaveCopy_Click(object sender, RoutedEventArgs e)
    {
        PropertiesGrid.CommitEdit(DataGridEditingUnit.Cell, true);
        PropertiesGrid.CommitEdit(DataGridEditingUnit.Row, true);
        string directory = Path.GetDirectoryName(_definition.SourcePath) ?? string.Empty;
        string fileName = Path.GetFileNameWithoutExtension(_definition.SourcePath) + "_edited.ent";
        var dialog = new SaveFileDialog
        {
            Title = "Save edited Fallout Tactics definition as",
            Filter = "Fallout Tactics entity (*.ent)|*.ent",
            DefaultExt = ".ent",
            AddExtension = true,
            InitialDirectory = directory,
            FileName = fileName,
            OverwritePrompt = true
        };

        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            Dictionary<int, string> changed = _rows
                .Where(row => !string.Equals(row.Value, row.OriginalValue, StringComparison.Ordinal))
                .ToDictionary(row => row.Id, row => row.Value);
            _definition.SaveCopy(dialog.FileName, changed);
            SavedPath = dialog.FileName;
            StatusText.Text = $"Saved and verified: {dialog.FileName}";
            MessageBox.Show(
                this,
                $"The edited definition was saved and parsed again successfully.\n\n{dialog.FileName}\n\nThe original game file was not changed.",
                "Definition saved",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or InvalidDataException or
            InvalidOperationException or FormatException or OverflowException)
        {
            MessageBox.Show(
                this,
                $"The definition was not saved.\n\n{exception.Message}",
                "Invalid .ent value",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private sealed class PropertyRow : INotifyPropertyChanged
    {
        private string _value;

        public PropertyRow(EntEditableProperty property)
        {
            Id = property.Id;
            Path = property.Path;
            TypeName = property.TypeName;
            OriginalValue = property.Value;
            _value = property.Value;
        }

        public int Id { get; }
        public string Path { get; }
        public string TypeName { get; }
        public string OriginalValue { get; }

        public string Value
        {
            get => _value;
            set
            {
                if (_value == value)
                    return;

                _value = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }
}
