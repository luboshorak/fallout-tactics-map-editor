using FTFormats.Mis;
using FTFormats.Ent;
using Microsoft.Win32;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Skynet_Tactics_Editor;

public partial class MainWindow : Window
{
    private const string CatalogDragFormat = "SkynetTacticsEditor.CatalogItem";

    private MisFile? _mission;
    private string? _currentPath;
    private string? _coreDirectory;
    private TileAssetCache? _tileAssets;
    private SpriteAssetCache? _spriteAssets;
    private LocalizationCatalog? _localization;
    private CancellationTokenSource? _textureLoadCancellation;
    private readonly UndoHistory _history = new();
    private readonly List<ICatalogItem> _catalogItems = [];
    private Point _catalogDragStart;
    private ICatalogItem? _catalogDragItem;
    private int? _copiedTilePrototypeId;
    private int? _copiedEntityIndex;
    private CopiedGroup? _copiedGroup;
    private string? _inventoryLibraryCoreDirectory;
    private Task<IReadOnlyList<GameInventoryDefinition>>? _inventoryLibraryTask;

    public MainWindow()
    {
        InitializeComponent();
        Viewport.StatusMessage += message => StatusText.Text = message;
        CatalogCategoryBox.ItemsSource = new[]
        {
            TileCategories.All,
            TileCategories.Floors,
            TileCategories.Walls,
            TileCategories.Objects,
            TileCategories.Characters,
            TileCategories.Roofs,
            TileCategories.Other
        };
        CatalogCategoryBox.SelectedItem = TileCategories.All;
        Loaded += MainWindow_Loaded;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        Loaded -= MainWindow_Loaded;
        string[] arguments = Environment.GetCommandLineArgs();

        if (arguments.Length > 1 &&
            File.Exists(arguments[1]) &&
            Path.GetExtension(arguments[1]).Equals(".mis", StringComparison.OrdinalIgnoreCase))
        {
            await LoadMissionAsync(arguments[1]);
        }
    }

    private async void OpenMission_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmDiscardChanges())
            return;

        var dialog = new OpenFileDialog
        {
            Title = "Open Fallout Tactics mission",
            Filter = "Fallout Tactics mission (*.mis)|*.mis|All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
            InitialDirectory = @"Z:\GOG Games\Fallout Tactics\core\campaigns\missions\core"
        };

        if (dialog.ShowDialog(this) != true)
            return;

        await LoadMissionAsync(dialog.FileName);
    }

    private async void SaveAs_Click(object sender, RoutedEventArgs e)
    {
        if (_mission is null || _currentPath is null)
            return;

        string directory = Path.GetDirectoryName(_currentPath) ?? string.Empty;
        string fileName = Path.GetFileNameWithoutExtension(_currentPath) + "_edited.mis";
        var dialog = new SaveFileDialog
        {
            Title = "Save edited mission as",
            Filter = "Fallout Tactics mission (*.mis)|*.mis",
            DefaultExt = ".mis",
            AddExtension = true,
            InitialDirectory = directory,
            FileName = fileName,
            OverwritePrompt = true
        };

        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            _mission.Save(dialog.FileName);

            // Reloading immediately verifies the newly written header, zlib stream and map manager.
            await LoadMissionAsync(dialog.FileName);
            StatusText.Text = $"Saved and verified by reopening: {dialog.FileName}";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(
                this,
                $"The mission could not be saved.\n\n{exception.Message}",
                "Save failed",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private async Task LoadMissionAsync(string path)
    {
        try
        {
            MisFile mission = MisFile.Load(path);

            if (mission.MapManager is null)
                throw new MisFormatException("The mission does not contain a mapManager section.");

            _mission = mission;
            _currentPath = path;
            _history.Clear();
            _copiedTilePrototypeId = null;
            _copiedEntityIndex = null;
            _copiedGroup = null;
            Viewport.CancelPlacement();
            ClearCatalog();
            Viewport.Map = mission.MapManager;
            Viewport.EntityFile = mission.EntityFile;
            HeightSlider.Minimum = Viewport.MinimumWorldY;
            HeightSlider.Maximum = Viewport.MaximumWorldY;
            HeightSlider.Value = Viewport.RecommendedMaxWorldY;
            HeightSlider.IsEnabled = Viewport.MinimumWorldY != Viewport.MaximumWorldY;
            HeightValueText.Text = Viewport.RecommendedMaxWorldY.ToString();
            SaveAsButton.IsEnabled = true;
            UpdateMapInfo();
            StatusText.Text = $"Loaded: {path}";
            UpdateSelectionPanel();
            UpdateTitle();
            UpdateHistoryButtons();

            string? coreDirectory = FindCoreDirectory(path);
            _coreDirectory = coreDirectory;

            if (coreDirectory is null)
            {
                StatusText.Text = "The map is loaded, but its core graphics folder could not be found.";
                return;
            }

            if (_localization is null ||
                !string.Equals(
                    _localization.CoreDirectory,
                    coreDirectory,
                    StringComparison.OrdinalIgnoreCase))
            {
                _localization = new LocalizationCatalog(coreDirectory);
            }

            Viewport.DisplayNameResolver = ResolveName;
            UpdateSelectionPanel();

            string tilesRoot = Path.Combine(coreDirectory, "tiles_0");

            if (_tileAssets is null ||
                !string.Equals(_tileAssets.TilesRoot, tilesRoot, StringComparison.OrdinalIgnoreCase))
            {
                _tileAssets = new TileAssetCache(tilesRoot);
            }

            Viewport.TileAssets = _tileAssets;

            if (_spriteAssets is null ||
                !string.Equals(
                    _spriteAssets.CoreDirectory,
                    coreDirectory,
                    StringComparison.OrdinalIgnoreCase))
            {
                _spriteAssets = new SpriteAssetCache(coreDirectory);
            }

            Viewport.SpriteAssets = _spriteAssets;
            _textureLoadCancellation?.Cancel();
            _textureLoadCancellation?.Dispose();
            _textureLoadCancellation = new CancellationTokenSource();
            CancellationToken cancellationToken = _textureLoadCancellation.Token;

            var progress = new Progress<TileLoadProgress>(item =>
            {
                StatusText.Text =
                    $"Loading tile graphics: {item.Processed:N0}/{item.Total:N0}" +
                    (item.Failed > 0 ? $"  •  failed: {item.Failed:N0}" : string.Empty);
            });
            var spriteProgress = new Progress<SpriteLoadProgress>(item =>
            {
                StatusText.Text =
                    $"Loading characters and interactive objects: {item.Processed:N0}/{item.Total:N0}" +
                    (item.Failed > 0 ? $"  •  no preview: {item.Failed:N0}" : string.Empty);
            });

            try
            {
                Task<TileLoadResult> tileTask = _tileAssets.PreloadAsync(
                    mission.MapManager.TilePrototypes,
                    progress,
                    cancellationToken);
                Task<SpriteLoadResult> spriteTask = _spriteAssets.PreloadAsync(
                    mission.EntityFile,
                    spriteProgress,
                    cancellationToken);
                await Task.WhenAll(tileTask, spriteTask);
                TileLoadResult result = await tileTask;
                SpriteLoadResult spriteResult = await spriteTask;

                if (!ReferenceEquals(_mission, mission))
                    return;

                Viewport.RefreshTextures();
                BuildCatalog(mission.MapManager);
                StatusText.Text =
                    $"Map and graphics loaded. " +
                    $"Cached: {result.CachedTotal:N0} building pieces and " +
                    $"{spriteResult.CachedTotal:N0} character and interactive-object sprites" +
                    (result.FailedNow > 0 ? $", missing tile graphics: {result.FailedNow:N0}" : string.Empty) +
                    (spriteResult.FailedNow > 0 ? $", objects without previews: {spriteResult.FailedNow:N0}" : string.Empty) +
                    ".";
            }
            catch (OperationCanceledException)
            {
                // A different mission was opened before this texture load finished.
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(
                this,
                $"The mission could not be opened.\n\n{exception.Message}",
                "Open failed",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void Viewport_SelectionChanged(object sender, EventArgs e)
    {
        UpdateSelectionPanel();
    }

    private void Viewport_MapModified(object sender, EventArgs e)
    {
        UpdateSelectionPanel();
        UpdateTitle();
        StatusText.Text = "The map has changed. Use Save a copy…";
    }

    private void Viewport_PlacementRequested(
        object sender,
        TilePlacementRequestedEventArgs e)
    {
        if (_mission?.MapManager is null)
            return;

        bool repeatPlacement = Viewport.IsRepeatPlacement;
        _history.Begin(_mission);

        try
        {
            _mission.AddTileFromPrototype(
                e.Prototype.Id,
                e.WorldX,
                e.WorldY,
                e.WorldZ,
                e.RegionIndex);
            _history.Commit(_mission);

            int visibleHeight = (int)Math.Round(HeightSlider.Value);
            Viewport.SetMap(_mission.MapManager, preserveView: true);
            Viewport.EntityFile = _mission.EntityFile;
            RestoreVisibleHeight(visibleHeight);
            TilePrototype currentPrototype = _mission.MapManager.TilePrototypes[e.Prototype.Id];

            if (repeatPlacement)
                Viewport.BeginPlacement(currentPrototype);
            else
                Viewport.CancelPlacement();

            UpdateMapInfo();
            UpdateTitle();
            UpdateHistoryButtons();
            UpdateSelectionPanel();
            StatusText.Text =
                $"Added: {Path.GetFileNameWithoutExtension(currentPrototype.Path).Replace('_', ' ')}." +
                (repeatPlacement ? " Click to place another; Esc stops building." : string.Empty);
        }
        catch (Exception exception) when (
            exception is InvalidOperationException or ArgumentOutOfRangeException or OverflowException)
        {
            _history.Cancel();
            MessageBox.Show(
                this,
                $"This item could not be added safely.\n\n{exception.Message}",
                "Item not added",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void Viewport_PlacementCancelled(object sender, EventArgs e)
    {
        CatalogList.SelectedItem = null;
        CatalogHintText.Text = "Choose an item, then click its destination in the map.";
        StatusText.Text = "Placement stopped.";
        UpdateSelectionPanel();
    }

    private void Viewport_RotationUnavailable(object sender, EventArgs e)
    {
        StatusText.Text =
            "This item has no other directional variant in the mission. Move the pointer away from the selection to zoom.";
    }

    private void Viewport_EntityPlacementRequested(
        object sender,
        EntityPlacementRequestedEventArgs e)
    {
        if (_mission?.EntityFile is null || _mission.MapManager is null)
            return;

        bool repeatPlacement = Viewport.IsRepeatPlacement;
        _history.Begin(_mission);

        try
        {
            _mission.AddEntityFromExisting(
                e.SourceEntity.Index,
                e.WorldX,
                e.WorldY,
                e.WorldZ);
            _history.Commit(_mission);

            int visibleHeight = (int)Math.Round(HeightSlider.Value);
            Viewport.SetMap(_mission.MapManager, preserveView: true);
            Viewport.EntityFile = _mission.EntityFile;
            RestoreVisibleHeight(visibleHeight);
            EntityInstance currentSource = _mission.EntityFile.Entities.First(
                entity => entity.Index == e.SourceEntity.Index);

            if (repeatPlacement)
                Viewport.BeginEntityPlacement(currentSource);
            else
                Viewport.CancelPlacement();

            UpdateMapInfo();
            UpdateTitle();
            UpdateHistoryButtons();
            UpdateSelectionPanel();
            string name = !string.IsNullOrWhiteSpace(currentSource.DisplayName)
                ? currentSource.DisplayName
                : Path.GetFileNameWithoutExtension(currentSource.EntityPath).Replace('_', ' ');
            StatusText.Text =
                $"Added character or object: {ResolveName(name)}." +
                (repeatPlacement ? " Click to add another; Esc stops placement." : string.Empty);
        }
        catch (Exception exception) when (
            exception is InvalidOperationException or ArgumentOutOfRangeException or
            OverflowException or MisFormatException)
        {
            _history.Cancel();
            MessageBox.Show(
                this,
                $"The character or object could not be added safely.\n\n{exception.Message}",
                "Object not added",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void Viewport_EditStarted(object sender, EventArgs e)
    {
        if (_mission is not null)
            _history.Begin(_mission);
    }

    private void Viewport_EditCompleted(object sender, EventArgs e)
    {
        if (_mission is not null)
            _history.Commit(_mission);

        UpdateHistoryButtons();
    }

    private void UpdateSelectionPanel()
    {
        TileInstance? instance = Viewport.SelectedInstance;
        EntityInstance? entity = Viewport.SelectedEntity;
        bool selected = Viewport.SelectedCount > 0;
        DeleteButton.IsEnabled = selected;
        DeleteButton.Content = "Delete selected item  (Delete)";
        MoveXMinusButton.IsEnabled = selected;
        MoveXPlusButton.IsEnabled = selected;
        MoveZMinusButton.IsEnabled = selected;
        MoveZPlusButton.IsEnabled = selected;
        bool singleSelection = Viewport.SelectedCount == 1;
        RotateSelectionLeftButton.IsEnabled = singleSelection;
        RotateSelectionRightButton.IsEnabled = singleSelection;
        EditEntityDefinitionButton.IsEnabled = false;
        EditEntityDefinitionButton.ToolTip =
            "Open the selected character's source definition and save a safe edited copy";
        CharacterPanel.Visibility = Visibility.Collapsed;
        VehicleCrewPanel.Visibility = Visibility.Collapsed;
        VehicleCrewText.Text = string.Empty;
        InteractionPanel.Visibility = Visibility.Collapsed;
        LockableCheckBox.Visibility = Visibility.Collapsed;
        LockedCheckBox.Visibility = Visibility.Collapsed;
        SensorOpenCheckBox.Visibility = Visibility.Collapsed;
        InteractionDifficultyLabel.Visibility = Visibility.Collapsed;
        InteractionDifficultyBox.Visibility = Visibility.Collapsed;
        ApplyInteractionButton.IsEnabled = false;
        SelectedEntityImage.Source = null;
        CharacterStatsText.Text = string.Empty;
        EquipmentText.Text = string.Empty;
        CharacterBehaviorText.Text = string.Empty;
        CharacterNameText.Text = "—";
        CharacterDescriptionText.Text = string.Empty;
        InventoryListBox.ItemsSource = null;
        InventorySelectionDescription.Text = string.Empty;
        InventoryPriceBox.Text = string.Empty;
        InventoryPriceBox.IsEnabled = false;
        ApplyInventoryPriceButton.IsEnabled = false;
        RemoveInventoryItemButton.IsEnabled = false;

        if (Viewport.IsExitFieldSelection)
        {
            int cells = Viewport.SelectedInstances.Count;
            RotateSelectionLeftButton.IsEnabled = false;
            RotateSelectionRightButton.IsEnabled = false;
            DeleteButton.Content = "Remove exit field  (Delete)";
            SelectionText.Text =
                $"Exit field\n{cells:N0} connected floor cells\n\n" +
                "Hold Ctrl and drag the green field to another matching floor area. " +
                "Only the exit flags move; the visible floor remains in place. " +
                "The nudge buttons move it by one complete grid cell. Delete removes the field without deleting the floor.";
            return;
        }

        if (Viewport.SelectedCount > 1)
        {
            int tiles = Viewport.SelectedInstances.Count;
            int entities = Viewport.SelectedEntities.Count;
            SelectionText.Text =
                $"{Viewport.SelectedCount:N0} items selected\n" +
                $"{tiles:N0} building pieces • {entities:N0} characters or objects\n\n" +
                "Ctrl + drag any selected item to move the group. Ctrl+C and Ctrl+V copy the complete group. " +
                "Group rotation is intentionally disabled. Delete removes the group; Ctrl+Z restores it.";
            return;
        }

        if (entity is not null)
        {
            string entityFriendlyName = !string.IsNullOrWhiteSpace(entity.DisplayName)
                ? ResolveName(entity.DisplayName)
                : !string.IsNullOrWhiteSpace(entity.EntityPath)
                    ? Path.GetFileNameWithoutExtension(entity.EntityPath).Replace('_', ' ')
                    : entity.ClassName;
            SelectionText.Text =
                $"{entityFriendlyName}\n" +
                $"{GetFriendlyEntityType(entity.ClassName)}\n\n" +
                "Hold Ctrl and drag with either mouse button to move it. Turn the wheel over it to rotate it.\n\n" +
                $"X: {entity.WorldX:0.##}   Y: {entity.WorldY:0.##}   Z: {entity.WorldZ:0.##}";

            if (entity.ClassName == "SpawnPoint")
            {
                SelectionText.Text =
                    $"Entry point\n\n" +
                    "Hold Ctrl and drag the cyan marker to move the mission entry point. " +
                    "The marker remains selectable even when technical guide entities are hidden.\n\n" +
                    $"X: {entity.WorldX:0.##}   Y: {entity.WorldY:0.##}   Z: {entity.WorldZ:0.##}";
                DeleteButton.Content = "Delete entry point  (Delete)";
            }

            if (entity.ClassName is "Actor" or "Vehicle")
            {
                UpdateCharacterPanel(entity);
                string? definitionPath = ResolveEntityDefinitionPath(entity.EntityPath);
                EditEntityDefinitionButton.IsEnabled = definitionPath is not null;
                EditEntityDefinitionButton.ToolTip = definitionPath is null
                    ? "The referenced .ent file was not found in the game data."
                    : definitionPath;
            }

            UpdateInteractionPanel(entity);

            return;
        }

        if (instance is null || _mission?.MapManager is null)
        {
            if (Viewport.IsPlacing && CatalogList.SelectedItem is ICatalogItem placing)
            {
                SelectionText.Text =
                    $"Placing: {placing.Name}\n\n" +
                    "Click in the map. Esc stops placement.";
                return;
            }

            SelectionText.Text =
                "Drag with either mouse button to pan. Hold Ctrl to select or move an item; Shift + left drag selects an area.";
            return;
        }

        TilePrototype prototype = _mission.MapManager.TilePrototypes[instance.TileId];
        string friendlyName = Path.GetFileNameWithoutExtension(prototype.Path)
            .Replace('_', ' ');
        SelectionText.Text =
            $"{friendlyName}\n\n" +
            "Hold Ctrl and drag with either mouse button to move it. Turn the wheel over it to change direction.\n\n" +
            $"X: {instance.WorldX}   Y: {instance.WorldY}   Z: {instance.WorldZ}";
    }

    private void UpdateInteractionPanel(EntityInstance entity)
    {
        EntityObjectInfo item = entity.ObjectInfo;
        bool isDoor = entity.ClassName is "Door" or "RotatingDoor";
        bool isScienceTerminal = item.GetInt32Property("Science Difficulty") is not null;
        bool looksLikeTerminal = entity.ClassName == "Switch" &&
            (item.EntityPath.Contains("terminal", StringComparison.OrdinalIgnoreCase) ||
             item.EntityPath.Contains("computer", StringComparison.OrdinalIgnoreCase) ||
             item.EntityPath.Contains("console", StringComparison.OrdinalIgnoreCase));

        if (!isDoor && !isScienceTerminal && !looksLikeTerminal)
            return;

        InteractionPanel.Visibility = Visibility.Visible;
        bool hasLockable = item.GetBooleanProperty("Is Lockable") is not null;
        bool hasLocked = item.GetBooleanProperty("Is Locked") is not null;
        bool hasSensor = item.GetBooleanProperty("Sensor Open") is not null;
        int? lockpickValue = item.GetInt32Property("Chance to Unlock");
        int? scienceValue = item.GetInt32Property("Science Difficulty");
        bool hasDifficulty = lockpickValue is not null || scienceValue is not null;

        LockableCheckBox.Visibility = hasLockable ? Visibility.Visible : Visibility.Collapsed;
        LockableCheckBox.IsChecked = item.GetBooleanProperty("Is Lockable");
        LockedCheckBox.Visibility = hasLocked ? Visibility.Visible : Visibility.Collapsed;
        LockedCheckBox.IsChecked = item.GetBooleanProperty("Is Locked");
        SensorOpenCheckBox.Visibility = hasSensor ? Visibility.Visible : Visibility.Collapsed;
        SensorOpenCheckBox.IsChecked = item.GetBooleanProperty("Sensor Open");
        InteractionDifficultyLabel.Visibility = hasDifficulty
            ? Visibility.Visible
            : Visibility.Collapsed;
        InteractionDifficultyBox.Visibility = hasDifficulty
            ? Visibility.Visible
            : Visibility.Collapsed;
        InteractionDifficultyLabel.Text = scienceValue is not null
            ? "Science difficulty"
            : "Lockpick modifier / chance";
        InteractionDifficultyBox.Text = (scienceValue ?? lockpickValue)?.ToString() ?? string.Empty;

        if (scienceValue is not null)
        {
            InteractionInfoText.Text =
                "Skill: Science (defined by the ScienceSwitch entity type).";
        }
        else if (hasLockable || hasLocked || lockpickValue is not null)
        {
            InteractionInfoText.Text =
                "Skill: Lockpick (defined by the door entity type).";
        }
        else if (looksLikeTerminal)
        {
            InteractionInfoText.Text =
                "This terminal is controlled by mission scripts and has no built-in skill check.";
        }
        else
        {
            InteractionInfoText.Text =
                "This door definition has no lock fields, so the game does not treat it as lockpickable.";
        }

        ApplyInteractionButton.IsEnabled =
            hasLockable || hasLocked || hasSensor || hasDifficulty;
    }

    private void ApplyInteractionSettings_Click(object sender, RoutedEventArgs e)
    {
        if (_mission?.EntityFile is null ||
            Viewport.SelectedEntity is not EntityInstance entity)
        {
            return;
        }

        EntityObjectInfo item = entity.ObjectInfo;
        string? numericProperty = item.GetInt32Property("Science Difficulty") is not null
            ? "Science Difficulty"
            : item.GetInt32Property("Chance to Unlock") is not null
                ? "Chance to Unlock"
                : null;

        if (numericProperty is not null &&
            !int.TryParse(InteractionDifficultyBox.Text.Trim(), out _))
        {
            MessageBox.Show(
                this,
                "Difficulty must be a whole number.",
                "Invalid interaction value",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        MisSnapshot before = _mission.CreateSnapshot();
        _history.Begin(_mission);

        try
        {
            if (item.GetBooleanProperty("Is Lockable") is not null)
                _mission.EntityFile.SetBooleanProperty(
                    item,
                    "Is Lockable",
                    LockableCheckBox.IsChecked == true);

            if (item.GetBooleanProperty("Is Locked") is not null)
                _mission.EntityFile.SetBooleanProperty(
                    item,
                    "Is Locked",
                    LockedCheckBox.IsChecked == true);

            if (item.GetBooleanProperty("Sensor Open") is not null)
                _mission.EntityFile.SetBooleanProperty(
                    item,
                    "Sensor Open",
                    SensorOpenCheckBox.IsChecked == true);

            if (numericProperty is not null)
            {
                int value = int.Parse(InteractionDifficultyBox.Text.Trim());
                _mission.EntityFile.SetInt32Property(item, numericProperty, value);
            }

            _history.Commit(_mission);
            RefreshAfterEntityEdit(
                entity.Index,
                "Interaction settings saved. Ctrl+Z restores the previous values.");
        }
        catch (Exception exception) when (
            exception is InvalidOperationException or ArgumentOutOfRangeException or
            OverflowException or MisFormatException)
        {
            _history.Cancel();
            _mission.RestoreSnapshot(before);
            RefreshAfterEntityEdit(entity.Index, "Interaction settings were not changed.");
            MessageBox.Show(
                this,
                $"The interaction settings could not be saved safely.\n\n{exception.Message}",
                "Interaction settings not changed",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void UpdateCharacterPanel(EntityInstance entity)
    {
        if (_mission?.EntityFile is null)
            return;

        CharacterPanel.Visibility = Visibility.Visible;

        if (_spriteAssets is not null &&
            _spriteAssets.TryGet(entity.SpritePath, entity.Direction, out SpriteVisual? visual) &&
            visual is not null)
        {
            SelectedEntityImage.Source = visual.Image;
        }

        EntityObjectInfo actor = entity.ObjectInfo;
        bool isVehicle = entity.ClassName == "Vehicle";
        EntityKindText.Text = isVehicle ? "VEHICLE" : "CHARACTER";
        EntityNameLabel.Text = isVehicle ? "VEHICLE NAME" : "CHARACTER NAME";
        CharacterNameText.Text = ResolveName(actor.DisplayName);
        CharacterDescriptionText.Text = ResolveDescription(actor.DisplayName);
        EntityPropertyInfo? currentAttributes = actor.Properties.FirstOrDefault(property =>
            property.Name.Equals("Current Attributes", StringComparison.OrdinalIgnoreCase));
        string level = actor.GetProperty("Level") ?? "—";
        string race = actor.GetProperty("Race Type") ?? actor.GetProperty("Item Type") ?? "—";
        string hitPoints = GetChildProperty(currentAttributes, "hitPoints") ?? "—";
        string actionPoints = GetChildProperty(currentAttributes, "actionPoints") ?? "—";
        string posture = actor.GetProperty("Posture") ?? actor.GetProperty("Start Posture") ?? "—";
        CharacterStatsText.Text =
            $"Level {level}  •  {race}\n" +
            $"Hit points {hitPoints}  •  Action points {actionPoints}\n" +
            $"Posture: {posture}";

        if (isVehicle)
            UpdateVehicleCrewPanel(actor);

        var (hand1Reference, hand1) = ResolveEquipment(actor, "Hand1");
        var (hand2Reference, hand2) = ResolveEquipment(actor, "Hand2");
        var (armourReference, armour) = ResolveEquipment(actor, "Armour");
        EntityObjectInfo? inventory = _mission.EntityFile.ResolveReference(actor, "Inventory");
        List<string> inventoryItems = inventory?.References
            .Where(reference => reference.Name.StartsWith("ILink", StringComparison.OrdinalIgnoreCase))
            .OrderBy(reference => reference.Name, StringComparer.OrdinalIgnoreCase)
            .Select(reference => _mission.EntityFile.FindObject(reference.TargetIndex))
            .Where(item => item is not null)
            .Select(item => DescribeObject(item!))
            .ToList() ?? [];
        EquipmentText.Text =
            $"Slot 1: {DescribeObject(hand1)}\n" +
            $"Slot 2: {DescribeObject(hand2)}\n" +
            $"Armour: {DescribeObject(armour)}\n" +
            $"Backpack: {(inventoryItems.Count == 0 ? "empty" : string.Join(", ", inventoryItems))}";

        var slots = new List<InventorySlotItem>();
        AddInventorySlot(slots, actor, hand1Reference, "Hand 1");
        AddInventorySlot(slots, actor, hand2Reference, "Hand 2");
        AddInventorySlot(slots, actor, armourReference, "Armour");

        if (inventory is not null)
        {
            foreach (EntityReference reference in inventory.References
                         .Where(reference =>
                             reference.TargetIndex > 0 &&
                             reference.Name.StartsWith("ILink", StringComparison.OrdinalIgnoreCase))
                         .OrderBy(reference => reference.Name, StringComparer.OrdinalIgnoreCase))
            {
                EntityObjectInfo? item = _mission.EntityFile.FindObject(reference.TargetIndex);

                if (item is not null)
                {
                    string suffix = reference.Name["ILink".Length..];
                    int quantity = inventory.GetInt32Property($"ILinkCnt{suffix}") ?? 1;
                    slots.Add(CreateInventorySlot(
                        inventory,
                        reference.Name,
                        item,
                        "Backpack",
                        quantity));
                }
            }
        }

        InventoryListBox.ItemsSource = slots;

        EntityObjectInfo? ai = _mission.EntityFile.ResolveReference(actor, "Attached");
        string nature = ai?.GetProperty("Nature") ?? "—";
        string clickSpeech = actor.GetProperty("Click Speech") ?? "—";
        string randomSpeech = actor.GetProperty("Random Speech") ?? "—";
        string tag = actor.GetProperty("Tag Name") ?? "—";
        string source = string.IsNullOrWhiteSpace(actor.EntityPath)
            ? "—"
            : Path.GetFileName(actor.EntityPath);
        CharacterBehaviorText.Text =
            $"AI: {nature}\n" +
            $"On click: {clickSpeech}\n" +
            $"Random speech: {randomSpeech}\n" +
            $"Script tag: {tag}\n" +
            $"Localization key: {actor.DisplayName}\n" +
            $"Definition: {source}";
    }

    private void UpdateVehicleCrewPanel(EntityObjectInfo vehicle)
    {
        if (_mission?.EntityFile is null)
            return;

        VehicleCrewPanel.Visibility = Visibility.Visible;
        EntityObjectInfo? driver = _mission.EntityFile.ResolveReference(vehicle, "driver");
        EntityObjectInfo? gunner = _mission.EntityFile.ResolveReference(vehicle, "gunner");
        var passengers = new List<string>();

        foreach (EntityReference reference in vehicle.References
                     .Where(reference =>
                         reference.TargetIndex > 0 &&
                         reference.Name.StartsWith("seat", StringComparison.OrdinalIgnoreCase))
                     .OrderBy(reference => reference.Name, StringComparer.OrdinalIgnoreCase))
        {
            EntityObjectInfo? passenger = _mission.EntityFile.FindObject(reference.TargetIndex);

            if (passenger is not null)
                passengers.Add(DescribeObject(passenger));
        }

        int capacity = vehicle.GetInt32Property("Num Passangers") ?? passengers.Count;
        VehicleCrewText.Text =
            $"Driver: {(driver is null ? "Empty" : DescribeObject(driver))}\n" +
            $"Gunner: {(gunner is null ? "Empty" : DescribeObject(gunner))}\n" +
            $"Passengers: {(passengers.Count == 0 ? "Empty" : string.Join(", ", passengers))}\n" +
            $"Passenger capacity: {capacity}";
    }

    private void AddInventorySlot(
        ICollection<InventorySlotItem> slots,
        EntityObjectInfo owner,
        string referenceName,
        string slotName)
    {
        if (_mission?.EntityFile?.ResolveReference(owner, referenceName) is not EntityObjectInfo item)
            return;

        slots.Add(CreateInventorySlot(owner, referenceName, item, slotName, 1));
    }

    private InventorySlotItem CreateInventorySlot(
        EntityObjectInfo owner,
        string referenceName,
        EntityObjectInfo item,
        string slotName,
        int quantity)
    {
        SpriteVisual? visual = null;
        _spriteAssets?.TryGet(item.SpritePath, 0, out visual);
        int price = item.GetInt32Property("ValueBase") ?? 0;
        string summary = quantity > 1
            ? $"{slotName}  •  {quantity:N0} pcs  •  {price:N0} caps each"
            : $"{slotName}  •  {price:N0} caps";
        return new InventorySlotItem(
            owner.Index,
            referenceName,
            item.Index,
            slotName,
            ResolveName(item.DisplayName),
            ResolveDescription(item.DisplayName),
            price,
            Math.Max(1, quantity),
            summary,
            visual?.Image);
    }

    private (string ReferenceName, EntityObjectInfo? Item) ResolveEquipment(
        EntityObjectInfo actor,
        string baseName)
    {
        if (_mission?.EntityFile is null)
            return (baseName, null);

        EntityObjectInfo? active = _mission.EntityFile.ResolveReference(actor, baseName);

        if (active is not null)
            return (baseName, active);

        string initialName = baseName + "_";
        EntityObjectInfo? initial = _mission.EntityFile.ResolveReference(actor, initialName);
        return initial is null ? (baseName, null) : (initialName, initial);
    }

    private void InventoryListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (RemoveInventoryItemButton is null)
            return;

        InventorySlotItem? item = InventoryListBox.SelectedItem as InventorySlotItem;
        RemoveInventoryItemButton.IsEnabled = item is not null;
        InventoryPriceBox.IsEnabled = item is not null;
        ApplyInventoryPriceButton.IsEnabled = item is not null;
        InventoryPriceBox.Text = item?.Price.ToString() ?? string.Empty;
        InventorySelectionDescription.Text = item?.Description ?? string.Empty;
    }

    private async void AddInventoryItem_Click(object sender, RoutedEventArgs e)
    {
        if (_mission?.EntityFile is null ||
            Viewport.SelectedEntity is not EntityInstance actor)
            return;

        InventoryCatalogEntry[] entries;

        try
        {
            AddInventoryItemButton.IsEnabled = false;
            Mouse.OverrideCursor = Cursors.Wait;
            StatusText.Text = "Loading the complete Fallout Tactics item library…";
            entries = await BuildInventoryCatalogAsync();
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or InvalidDataException or
            MisFormatException or OverflowException)
        {
            MessageBox.Show(
                this,
                $"The complete item library could not be loaded.\n\n{exception.Message}",
                "Item library unavailable",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }
        finally
        {
            Mouse.OverrideCursor = null;
            AddInventoryItemButton.IsEnabled = true;
        }

        if (entries.Length == 0)
        {
            MessageBox.Show(
                this,
                "No safely importable inventory definitions were found in the installed game data.",
                "Empty catalog",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var picker = new InventoryItemPickerWindow(entries) { Owner = this };

        if (picker.ShowDialog() != true || picker.SelectedEntry is not InventoryCatalogEntry selected)
            return;

        MisSnapshot before = _mission.CreateSnapshot();
        _history.Begin(_mission);

        try
        {
            EntityObjectInfo added = selected.SourceIndex is int sourceIndex
                ? _mission.AddInventoryItem(actor.Index, sourceIndex)
                : selected.DefinitionPath is not null
                    ? _mission.AddInventoryItemFromDefinition(
                        actor.Index,
                        EntDefinition.Load(selected.DefinitionPath))
                    : throw new InvalidOperationException("The selected item has no import source.");

            if (!_mission.EntityFile!.SetInt32Property(added, "ValueBase", picker.SelectedPrice))
                throw new InvalidOperationException("The price cannot be stored safely.");

            _history.Commit(_mission);
            RefreshAfterEntityEdit(
                actor.Index,
                $"Added to backpack: {selected.Name}. Ctrl+Z restores the previous inventory.");
        }
        catch (Exception exception) when (
            exception is InvalidOperationException or ArgumentOutOfRangeException or
            OverflowException or MisFormatException)
        {
            _history.Cancel();
            _mission.RestoreSnapshot(before);
            RefreshAfterEntityEdit(actor.Index, "The inventory was not changed.");
            MessageBox.Show(
                this,
                $"The item could not be added safely.\n\n{exception.Message}",
                "Item not added",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void ApplyInventoryPrice_Click(object sender, RoutedEventArgs e)
    {
        if (_mission?.EntityFile is null ||
            Viewport.SelectedEntity is not EntityInstance actor ||
            InventoryListBox.SelectedItem is not InventorySlotItem slot)
        {
            return;
        }

        if (!int.TryParse(InventoryPriceBox.Text.Trim(), out int price) || price < 0)
        {
            MessageBox.Show(
                this,
                "Price must be a non-negative whole number.",
                "Invalid price",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        EntityObjectInfo item = _mission.EntityFile.FindObject(slot.TargetIndex) ??
            throw new InvalidOperationException("The inventory item no longer exists.");

        if (item.GetInt32Property("ValueBase") == price)
            return;

        MisSnapshot before = _mission.CreateSnapshot();
        _history.Begin(_mission);

        try
        {
            if (!_mission.EntityFile.SetInt32Property(item, "ValueBase", price))
                throw new InvalidOperationException("The price cannot be stored safely.");

            _history.Commit(_mission);
            RefreshAfterEntityEdit(
                actor.Index,
                $"The price of {slot.ItemName} is now {price:N0} caps. Ctrl+Z restores the old price.");
        }
        catch (Exception exception) when (
            exception is InvalidOperationException or ArgumentOutOfRangeException or
            OverflowException or MisFormatException)
        {
            _history.Cancel();
            _mission.RestoreSnapshot(before);
            RefreshAfterEntityEdit(actor.Index, "The price was not changed.");
            MessageBox.Show(
                this,
                $"The price could not be changed safely.\n\n{exception.Message}",
                "Price not changed",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private async Task<InventoryCatalogEntry[]> BuildInventoryCatalogAsync()
    {
        if (_mission?.EntityFile is null)
            return [];

        HashSet<int> positioned = _mission.EntityFile.Entities
            .Select(entity => entity.Index)
            .ToHashSet();
        InventoryCatalogEntry[] missionItems = _mission.EntityFile.Objects
            .Where(item => !positioned.Contains(item.Index))
            .Where(item =>
                item.GetInt32Property("ValueBase") is not null &&
                !string.IsNullOrWhiteSpace(item.EntityPath) &&
                !string.IsNullOrWhiteSpace(item.SpritePath))
            .GroupBy(item => item.EntityPath, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .Select(item =>
            {
                SpriteVisual? visual = null;
                _spriteAssets?.TryGet(item.SpritePath, 0, out visual);
                return new InventoryCatalogEntry(
                    item.Index,
                    null,
                    NormalizeInventoryDefinitionKey(item.EntityPath) is string key && key.Length > 0
                        ? key
                        : $"mission:{item.Index}",
                    ResolveName(item.DisplayName),
                    ResolveDescription(item.DisplayName),
                    GetInventoryCategory(item.ClassName),
                    item.GetInt32Property("ValueBase") ?? 0,
                    item.SpritePath,
                    visual?.Image);
            })
            .ToArray();

        IReadOnlyList<GameInventoryDefinition> definitions =
            await GetGameInventoryDefinitionsAsync();

        if (_spriteAssets is not null)
        {
            await _spriteAssets.PreloadResourcesAsync(
                definitions.Select(definition => definition.SpritePath),
                null,
                CancellationToken.None);
        }

        InventoryCatalogEntry[] gameItems = definitions.Select(definition =>
        {
            SpriteVisual? visual = null;
            _spriteAssets?.TryGet(definition.SpritePath, 0, out visual);
            return new InventoryCatalogEntry(
                null,
                definition.DefinitionPath,
                definition.CatalogKey,
                ResolveName(definition.DisplayName),
                ResolveDescription(definition.DisplayName),
                GetInventoryCategory(definition.ClassName),
                definition.Price,
                definition.SpritePath,
                visual?.Image);
        }).ToArray();

        return missionItems
            .Concat(gameItems)
            .GroupBy(
                item => item.CatalogKey,
                StringComparer.OrdinalIgnoreCase)
            .Select(group => group.FirstOrDefault(item => item.SourceIndex is not null) ?? group.First())
            .OrderBy(item => item.Category, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }

    private Task<IReadOnlyList<GameInventoryDefinition>> GetGameInventoryDefinitionsAsync()
    {
        if (_coreDirectory is null)
            return Task.FromResult<IReadOnlyList<GameInventoryDefinition>>([]);

        if (!string.Equals(
                _inventoryLibraryCoreDirectory,
                _coreDirectory,
                StringComparison.OrdinalIgnoreCase))
        {
            _inventoryLibraryCoreDirectory = _coreDirectory;
            _inventoryLibraryTask = Task.Run<IReadOnlyList<GameInventoryDefinition>>(() =>
                LoadGameInventoryDefinitions(_coreDirectory));
        }

        return _inventoryLibraryTask ??
            Task.FromResult<IReadOnlyList<GameInventoryDefinition>>([]);
    }

    private static IReadOnlyList<GameInventoryDefinition> LoadGameInventoryDefinitions(
        string coreDirectory)
    {
        string[] roots =
        {
            Path.Combine(coreDirectory, "entities"),
            Path.Combine(coreDirectory, "entities_0", "entities")
        };
        var definitions = new Dictionary<string, GameInventoryDefinition>(
            StringComparer.OrdinalIgnoreCase);

        foreach (string definitionsRoot in roots.Where(Directory.Exists))
        {
            foreach (string path in Directory.EnumerateFiles(
                         definitionsRoot,
                         "*.ent",
                         SearchOption.AllDirectories))
            {
                string key = NormalizeInventoryDefinitionKey(
                    Path.GetRelativePath(definitionsRoot, path));

                if (definitions.ContainsKey(key))
                    continue;

                EntDefinition definition;

                try
                {
                    definition = EntDefinition.Load(path);
                }
                catch (Exception exception) when (
                    exception is IOException or UnauthorizedAccessException or
                    InvalidDataException or OverflowException)
                {
                    // A broken loose mod definition must not hide the valid base-game
                    // library that follows it in entities_0.
                    continue;
                }

                if (definition.ClassName == "TrapTrigger" ||
                    !int.TryParse(definition.GetRootValue("ValueBase"), out int price))
                {
                    continue;
                }

                string displayName = definition.GetRootValue("Display Name") ??
                    Path.GetFileNameWithoutExtension(path);
                string spritePath = definition.GetRootValue("Sprite") ?? string.Empty;
                definitions.Add(key, new GameInventoryDefinition(
                    path,
                    key,
                    definition.ClassName,
                    displayName,
                    spritePath,
                    Math.Max(0, price)));
            }
        }

        return definitions.Values.ToArray();
    }

    private static string NormalizeInventoryDefinitionKey(string path)
    {
        string normalized = path.Replace('\\', '/').TrimStart('/');
        int entities = normalized.IndexOf("entities/", StringComparison.OrdinalIgnoreCase);

        if (entities >= 0)
            normalized = normalized[(entities + "entities/".Length)..];

        return normalized;
    }

    private void RemoveInventoryItem_Click(object sender, RoutedEventArgs e)
    {
        if (_mission?.EntityFile is null ||
            Viewport.SelectedEntity is not EntityInstance actor ||
            InventoryListBox.SelectedItem is not InventorySlotItem slot)
        {
            return;
        }

        MisSnapshot before = _mission.CreateSnapshot();
        _history.Begin(_mission);

        try
        {
            EntityObjectInfo owner = _mission.EntityFile.FindObject(slot.OwnerIndex) ??
                throw new InvalidOperationException("The inventory owner no longer exists.");
            EntityObjectInfo item = _mission.EntityFile.FindObject(slot.TargetIndex) ??
                throw new InvalidOperationException("The inventory item no longer exists.");

            if (!_mission.EntityFile.SetReference(owner, slot.ReferenceName, null))
                throw new InvalidOperationException("This inventory slot cannot be changed safely.");

            bool stillReferenced = _mission.EntityFile.Objects
                .SelectMany(entity => entity.References)
                .Any(reference => reference.TargetIndex == item.Index);

            if (!stillReferenced)
                _mission.RemoveEntity(item.Index);

            _history.Commit(_mission);
            RefreshAfterEntityEdit(
                actor.Index,
                $"Removed from inventory: {slot.ItemName}. Ctrl+Z restores it.");
        }
        catch (Exception exception) when (
            exception is InvalidOperationException or ArgumentOutOfRangeException or
            OverflowException or MisFormatException)
        {
            _history.Cancel();
            _mission.RestoreSnapshot(before);
            RefreshAfterEntityEdit(actor.Index, "The inventory was not changed.");
            MessageBox.Show(
                this,
                $"The item could not be removed safely.\n\n{exception.Message}",
                "Inventory not changed",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void RefreshAfterEntityEdit(int selectedEntityIndex, string message)
    {
        int visibleHeight = (int)Math.Round(HeightSlider.Value);
        Viewport.SetMap(_mission?.MapManager, preserveView: true);
        Viewport.EntityFile = _mission?.EntityFile;

        if (_mission?.MapManager is not null)
        {
            RestoreVisibleHeight(visibleHeight);
            BuildCatalog(_mission.MapManager);
        }

        Viewport.SelectEntity(selectedEntityIndex);
        UpdateMapInfo();
        UpdateTitle();
        UpdateHistoryButtons();
        StatusText.Text = message;
    }

    private static string? GetChildProperty(EntityPropertyInfo? parent, string name)
    {
        return parent?.Children?.FirstOrDefault(property =>
            property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value;
    }

    private string DescribeObject(EntityObjectInfo? item)
    {
        if (item is null)
            return "—";

        if (!string.IsNullOrWhiteSpace(item.DisplayName))
            return ResolveName(item.DisplayName);

        if (!string.IsNullOrWhiteSpace(item.EntityPath))
            return Path.GetFileNameWithoutExtension(item.EntityPath).Replace('_', ' ');

        return item.ClassName;
    }

    private string ResolveName(string key) => _localization?.ResolveName(key) ?? key;

    private string ResolveDescription(string key) =>
        _localization?.ResolveDescription(key) ?? string.Empty;

    private static string GetInventoryCategory(string className) => className switch
    {
        "Weapon" => "Weapons",
        "Ammo" => "Ammunition",
        "Armour" => "Armour",
        "Consumable" or "SkillConsumable" => "Food, medicine & consumables",
        "Lockpick" => "Tools",
        "Trap" => "Traps & explosives",
        "Book" => "Books",
        "GenericItem" => "Miscellaneous",
        _ => "Other"
    };

    private void MoveXMinus_Click(object sender, RoutedEventArgs e) => Viewport.MoveSelection(-1, 0);
    private void MoveXPlus_Click(object sender, RoutedEventArgs e) => Viewport.MoveSelection(1, 0);
    private void MoveZMinus_Click(object sender, RoutedEventArgs e) => Viewport.MoveSelection(0, -1);
    private void MoveZPlus_Click(object sender, RoutedEventArgs e) => Viewport.MoveSelection(0, 1);
    private void RotateSelectionLeft_Click(object sender, RoutedEventArgs e) => Viewport.RotateSelectedLeft();
    private void RotateSelectionRight_Click(object sender, RoutedEventArgs e) => Viewport.RotateSelectedRight();
    private void FitMap_Click(object sender, RoutedEventArgs e) => Viewport.FitMap();
    private void GameView_Click(object sender, RoutedEventArgs e)
    {
        if (_mission?.MapManager is null)
            return;

        ShowActorsCheckBox.IsChecked = true;
        ShowEntitiesCheckBox.IsChecked = true;
        ShowGuidesCheckBox.IsChecked = false;
        ShowMapFieldsCheckBox.IsChecked = true;
        RestoreVisibleHeight(Viewport.RecommendedMaxWorldY);
        Viewport.SetEntityVisibility(actors: true, gameEntities: true, guides: false);
        Viewport.SetMapFieldsVisibility(true);
        StatusText.Text = "Game view restored. Entry and exit fields remain visible as editor overlays.";
    }

    private void RotateLeft_Click(object sender, RoutedEventArgs e) => Viewport.RotateViewLeft();
    private void RotateRight_Click(object sender, RoutedEventArgs e) => Viewport.RotateViewRight();
    private void Help_Click(object sender, RoutedEventArgs e) =>
        new HelpWindow { Owner = this }.ShowDialog();

    private void EditEntityDefinition_Click(object sender, RoutedEventArgs e)
    {
        EntityInstance? entity = Viewport.SelectedEntity;
        string? path = entity is null ? null : ResolveEntityDefinitionPath(entity.EntityPath);

        if (path is null)
        {
            MessageBox.Show(
                this,
                "The selected character's .ent definition was not found in the extracted game data.",
                "Definition not found",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        try
        {
            var editor = new EntDefinitionWindow(path) { Owner = this };
            editor.ShowDialog();

            if (editor.SavedPath is not null)
                StatusText.Text = $"Saved a verified .ent definition copy: {editor.SavedPath}";
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or InvalidDataException or
            InvalidOperationException or OverflowException)
        {
            MessageBox.Show(
                this,
                $"The .ent definition could not be opened safely.\n\n{exception.Message}",
                "Definition not opened",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void Delete_Click(object sender, RoutedEventArgs e) => DeleteSelection();

    private void Undo_Click(object sender, RoutedEventArgs e) => Undo();

    private void Redo_Click(object sender, RoutedEventArgs e) => Redo();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        bool control = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        bool shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);

        if (Keyboard.FocusedElement is TextBox)
            return;

        if (control && (e.Key == Key.Y || (shift && e.Key == Key.Z)))
        {
            Redo();
            e.Handled = true;
        }
        else if (control && e.Key == Key.Z)
        {
            Undo();
            e.Handled = true;
        }
        else if (control && e.Key == Key.C)
        {
            CopySelectionForPlacement();
            e.Handled = true;
        }
        else if (control && e.Key == Key.V)
        {
            BeginCopiedPlacement();
            e.Handled = true;
        }
        else if (!control && !shift && e.Key == Key.Q && Viewport.SelectedCount == 1)
        {
            Viewport.RotateSelectedLeft();
            e.Handled = true;
        }
        else if (!control && !shift && e.Key == Key.E && Viewport.SelectedCount == 1)
        {
            Viewport.RotateSelectedRight();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            if (Viewport.IsPlacing)
                Viewport.CancelPlacement();
            else
                Viewport.ClearSelection();

            e.Handled = true;
        }
        else if (e.Key == Key.Delete && !Viewport.IsPlacing)
        {
            DeleteSelection();
            e.Handled = true;
        }
    }

    private void HeightSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (Viewport is null || HeightValueText is null)
            return;

        int value = (int)Math.Round(e.NewValue);
        HeightValueText.Text = value.ToString();
        Viewport.SetVisibleMaximumHeight(value);
    }

    private void EntityLayer_Changed(object sender, RoutedEventArgs e)
    {
        if (Viewport is null || ShowActorsCheckBox is null ||
            ShowEntitiesCheckBox is null || ShowGuidesCheckBox is null)
        {
            return;
        }

        Viewport.SetEntityVisibility(
            ShowActorsCheckBox.IsChecked == true,
            ShowEntitiesCheckBox.IsChecked == true,
            ShowGuidesCheckBox.IsChecked == true);
    }

    private void MapFields_Changed(object sender, RoutedEventArgs e)
    {
        if (Viewport is null || ShowMapFieldsCheckBox is null)
            return;

        Viewport.SetMapFieldsVisibility(ShowMapFieldsCheckBox.IsChecked == true);
    }

    private void CatalogFilter_Changed(object sender, RoutedEventArgs e)
    {
        if (CatalogList is null || CatalogSearchBox is null || CatalogCategoryBox is null)
            return;

        string search = CatalogSearchBox.Text.Trim();
        string category = CatalogCategoryBox.SelectedItem as string ?? TileCategories.All;
        ICatalogItem[] filtered = _catalogItems
            .Where(item => category == TileCategories.All || item.Category == category)
            .Where(item => search.Length == 0 ||
                item.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase) ||
                GetCatalogSearchPath(item).Contains(search, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        CatalogList.ItemsSource = filtered;

        if (_catalogItems.Count > 0 && !Viewport.IsPlacing)
            CatalogHintText.Text =
                $"Showing {filtered.Length:N0} items. Drag one into the map to build.";
    }

    private void CatalogList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CatalogList.SelectedItem is not ICatalogItem item)
            return;

        if (item is TileCatalogItem tile)
            Viewport.BeginPlacement(tile.Prototype);
        else if (item is EntityCatalogItem entity)
            Viewport.BeginEntityPlacement(entity.SourceEntity);
        else
            return;

        CatalogHintText.Text =
            $"Placing “{item.Name}”. Press Esc to stop.";
        StatusText.Text = "Move into the map and click where you want to place the item.";
        UpdateSelectionPanel();
    }

    private void CatalogList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _catalogDragStart = e.GetPosition(CatalogList);
        _catalogDragItem = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject)?.DataContext
            as ICatalogItem;
    }

    private void CatalogList_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _catalogDragItem is null)
            return;

        Point current = e.GetPosition(CatalogList);

        if (Math.Abs(current.X - _catalogDragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(current.Y - _catalogDragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        ICatalogItem item = _catalogDragItem;
        BeginCatalogPlacement(item!, repeat: false);
        var data = new DataObject(CatalogDragFormat, item);

        try
        {
            DragDrop.DoDragDrop(CatalogList, data, DragDropEffects.Copy);
        }
        finally
        {
            _catalogDragItem = null;

            if (Viewport.IsPlacing && !Viewport.IsRepeatPlacement)
                Viewport.CancelPlacement();
        }
    }

    private void Viewport_DragEnter(object sender, DragEventArgs e)
    {
        if (!TryGetCatalogItem(e.Data, out ICatalogItem? item))
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        BeginCatalogPlacement(item!, repeat: false);
        Viewport.PreviewPlacementAt(e.GetPosition(Viewport));
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
    }

    private void Viewport_DragOver(object sender, DragEventArgs e)
    {
        if (!TryGetCatalogItem(e.Data, out _))
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        Viewport.PreviewPlacementAt(e.GetPosition(Viewport));
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
    }

    private void Viewport_DragLeave(object sender, DragEventArgs e)
    {
        if (Viewport.IsPlacing && !Viewport.IsRepeatPlacement)
            Viewport.CancelPlacement();

        e.Handled = true;
    }

    private void Viewport_Drop(object sender, DragEventArgs e)
    {
        if (!TryGetCatalogItem(e.Data, out ICatalogItem? item))
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        if (!Viewport.IsPlacing)
            BeginCatalogPlacement(item!, repeat: false);

        bool placed = Viewport.CommitPlacementAt(e.GetPosition(Viewport));
        e.Effects = placed ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void BeginCatalogPlacement(ICatalogItem item, bool repeat)
    {
        if (item is TileCatalogItem tile)
            Viewport.BeginPlacement(tile.Prototype, repeat);
        else if (item is EntityCatalogItem entity)
            Viewport.BeginEntityPlacement(entity.SourceEntity, repeat);
    }

    private static bool TryGetCatalogItem(IDataObject data, out ICatalogItem? item)
    {
        item = data.GetDataPresent(CatalogDragFormat)
            ? data.GetData(CatalogDragFormat) as ICatalogItem
            : null;
        return item is not null;
    }

    private static T? FindAncestor<T>(DependencyObject? source) where T : DependencyObject
    {
        while (source is not null)
        {
            if (source is T result)
                return result;

            source = VisualTreeHelper.GetParent(source);
        }

        return null;
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!ConfirmDiscardChanges())
            e.Cancel = true;

        if (!e.Cancel)
            _textureLoadCancellation?.Cancel();
    }

    private bool ConfirmDiscardChanges()
    {
        if (_mission?.IsModified != true)
            return true;

        MessageBoxResult result = MessageBox.Show(
            this,
            "The map contains unsaved changes. Discard them?",
            "Unsaved changes",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        return result == MessageBoxResult.Yes;
    }

    private void UpdateTitle()
    {
        string marker = _mission?.IsModified == true ? " *" : string.Empty;
        string file = _currentPath is null ? string.Empty : $" — {Path.GetFileName(_currentPath)}";
        Title = $"Skynet Tactics Editor{file}{marker}";
    }

    private void Undo()
    {
        if (_mission is null || !_history.Undo(_mission))
            return;

        RefreshMissionAfterHistory("The last change was undone.");
    }

    private void Redo()
    {
        if (_mission is null || !_history.Redo(_mission))
            return;

        RefreshMissionAfterHistory("The undone change was redone.");
    }

    private void RefreshMissionAfterHistory(string message)
    {
        int visibleHeight = (int)Math.Round(HeightSlider.Value);
        Viewport.SetMap(_mission?.MapManager, preserveView: true);
        Viewport.EntityFile = _mission?.EntityFile;

        if (_mission?.MapManager is not null)
        {
            RestoreVisibleHeight(visibleHeight);
            BuildCatalog(_mission.MapManager);
        }

        UpdateMapInfo();
        UpdateSelectionPanel();
        UpdateTitle();
        UpdateHistoryButtons();
        StatusText.Text = message;
    }

    private void UpdateHistoryButtons()
    {
        UndoButton.IsEnabled = _history.CanUndo;
        RedoButton.IsEnabled = _history.CanRedo;
    }

    private void DeleteSelection()
    {
        if (_mission?.MapManager is null)
            return;

        TileInstance[] tiles = Viewport.SelectedInstances.ToArray();
        EntityInstance[] entities = Viewport.SelectedEntities.ToArray();

        if (tiles.Length == 0 && entities.Length == 0)
            return;

        if (Viewport.IsExitFieldSelection)
        {
            _history.Begin(_mission);

            foreach (TileInstance tile in tiles)
                tile.SetExit(false);

            _history.Commit(_mission);
            int visibleHeight = (int)Math.Round(HeightSlider.Value);
            Viewport.SetMap(_mission.MapManager, preserveView: true);
            Viewport.EntityFile = _mission.EntityFile;
            RestoreVisibleHeight(visibleHeight);
            UpdateMapInfo();
            UpdateSelectionPanel();
            UpdateTitle();
            UpdateHistoryButtons();
            StatusText.Text =
                $"Removed an exit field containing {tiles.Length:N0} cells. The floor was not deleted; Ctrl+Z restores the field.";
            return;
        }

        _history.Begin(_mission);

        try
        {
            int selectedCount = tiles.Length + entities.Length;
            string deletedName = selectedCount > 1
                ? $"{selectedCount:N0} items"
                : tiles.Length == 1
                    ? Path.GetFileNameWithoutExtension(
                        _mission.MapManager.TilePrototypes[tiles[0].TileId].Path).Replace('_', ' ')
                    : !string.IsNullOrWhiteSpace(entities[0].DisplayName)
                        ? ResolveName(entities[0].DisplayName)
                        : Path.GetFileNameWithoutExtension(entities[0].EntityPath).Replace('_', ' ');

            foreach ((int regionIndex, int indexInRegion) in tiles
                         .Select(tile => (tile.RegionIndex, tile.IndexInRegion))
                         .OrderBy(item => item.RegionIndex)
                         .ThenByDescending(item => item.IndexInRegion))
            {
                _mission.RemoveTile(regionIndex, indexInRegion);
            }

            foreach (int entityIndex in entities.Select(entity => entity.Index).Distinct())
            {
                if (_mission.EntityFile?.FindObject(entityIndex) is not null)
                    _mission.RemoveEntity(entityIndex);
            }

            _history.Commit(_mission);
            int visibleHeight = (int)Math.Round(HeightSlider.Value);
            Viewport.SetMap(_mission.MapManager, preserveView: true);
            Viewport.EntityFile = _mission.EntityFile;
            RestoreVisibleHeight(visibleHeight);
            BuildCatalog(_mission.MapManager);
            UpdateMapInfo();
            UpdateSelectionPanel();
            UpdateTitle();
            UpdateHistoryButtons();
            StatusText.Text = $"Deleted: {deletedName}. Ctrl+Z restores it.";
        }
        catch (Exception exception) when (
            exception is InvalidOperationException or ArgumentOutOfRangeException or
            OverflowException or MisFormatException)
        {
            _history.Cancel();
            MessageBox.Show(
                this,
                $"The item could not be deleted safely.\n\n{exception.Message}",
                "Item not deleted",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void CopySelectionForPlacement()
    {
        if (Viewport.SelectedCount == 0)
        {
            StatusText.Text = "Select one or more items before copying them.";
            return;
        }

        if (Viewport.IsExitFieldSelection)
        {
            StatusText.Text =
                "Exit fields are moved as mission areas rather than copied as building pieces.";
            return;
        }

        if (Viewport.SelectedCount > 1)
        {
            _copiedGroup = new CopiedGroup(
                Viewport.SelectedInstances.Select(tile => new CopiedTile(
                    tile.TileId,
                    tile.WorldX,
                    tile.WorldY,
                    tile.WorldZ,
                    tile.RegionIndex,
                    tile.IndexInRegion)).ToArray(),
                Viewport.SelectedEntities.Select(entity => new CopiedEntity(
                    entity.Index,
                    entity.WorldX,
                    entity.WorldY,
                    entity.WorldZ)).ToArray());
            _copiedTilePrototypeId = null;
            _copiedEntityIndex = null;
            StatusText.Text =
                $"Copied {Viewport.SelectedCount:N0} items. Ctrl+V creates a selected copy one grid step away.";
            return;
        }

        _copiedGroup = null;

        if (Viewport.SelectedInstance is TileInstance tile)
        {
            _copiedTilePrototypeId = tile.TileId;
            _copiedEntityIndex = null;
            StatusText.Text = "Building piece copied. Press Ctrl+V, then click its new position.";
        }
        else if (Viewport.SelectedEntity is EntityInstance entity)
        {
            _copiedTilePrototypeId = null;
            _copiedEntityIndex = entity.Index;
            StatusText.Text = "Character or object copied. Press Ctrl+V, then click its new position.";
        }
    }

    private void BeginCopiedPlacement()
    {
        if (_mission?.MapManager is null)
            return;

        if (_copiedGroup is not null)
        {
            PasteCopiedGroup();
            return;
        }

        if (_copiedTilePrototypeId is int prototypeId &&
            prototypeId >= 0 && prototypeId < _mission.MapManager.TilePrototypes.Count)
        {
            Viewport.BeginPlacement(_mission.MapManager.TilePrototypes[prototypeId], repeat: false);
            StatusText.Text = "Click where you want to paste the copied building piece. Esc cancels.";
            UpdateSelectionPanel();
            return;
        }

        if (_copiedEntityIndex is int entityIndex &&
            _mission.EntityFile?.Entities.FirstOrDefault(entity => entity.Index == entityIndex) is EntityInstance source)
        {
            Viewport.BeginEntityPlacement(source, repeat: false);
            StatusText.Text = "Click where you want to paste the copied character or object. Esc cancels.";
            UpdateSelectionPanel();
            return;
        }

        StatusText.Text = "Nothing is available to paste. Select one item and press Ctrl+C first.";
    }

    private void PasteCopiedGroup()
    {
        if (_mission?.MapManager is null || _copiedGroup is null)
            return;

        const int pasteOffset = 6;
        CopiedGroup source = _copiedGroup;
        _history.Begin(_mission);

        try
        {
            var pastedTiles = new List<CopiedTile>(source.Tiles.Count);
            var pastedEntities = new List<CopiedEntity>(source.Entities.Count);

            foreach (CopiedTile tile in source.Tiles)
            {
                TileInstance added = _mission.AddTileFromPrototype(
                    tile.PrototypeId,
                    checked(tile.WorldX + pasteOffset),
                    tile.WorldY,
                    checked(tile.WorldZ + pasteOffset),
                    tile.RegionIndex);
                pastedTiles.Add(new CopiedTile(
                    added.TileId,
                    added.WorldX,
                    added.WorldY,
                    added.WorldZ,
                    added.RegionIndex,
                    added.IndexInRegion));
            }

            foreach (CopiedEntity entity in source.Entities)
            {
                EntityInstance added = _mission.AddEntityFromExisting(
                    entity.SourceIndex,
                    entity.WorldX + pasteOffset,
                    entity.WorldY,
                    entity.WorldZ + pasteOffset);
                pastedEntities.Add(new CopiedEntity(
                    added.Index,
                    added.WorldX,
                    added.WorldY,
                    added.WorldZ));
            }

            _history.Commit(_mission);
            _copiedGroup = new CopiedGroup(pastedTiles, pastedEntities);
            int visibleHeight = (int)Math.Round(HeightSlider.Value);
            Viewport.SetMap(_mission.MapManager, preserveView: true);
            Viewport.EntityFile = _mission.EntityFile;
            RestoreVisibleHeight(visibleHeight);
            Viewport.SelectItems(
                pastedTiles.Select(tile => (tile.RegionIndex, tile.IndexInRegion)),
                pastedEntities.Select(entity => entity.SourceIndex));
            BuildCatalog(_mission.MapManager);
            UpdateMapInfo();
            UpdateSelectionPanel();
            UpdateTitle();
            UpdateHistoryButtons();
            StatusText.Text =
                $"Pasted {pastedTiles.Count + pastedEntities.Count:N0} items. The copy remains selected; hold Ctrl and drag to place it.";
        }
        catch (Exception exception) when (
            exception is InvalidOperationException or ArgumentOutOfRangeException or
            OverflowException or MisFormatException)
        {
            _history.Cancel();
            MessageBox.Show(
                this,
                $"The selected group could not be copied safely.\n\n{exception.Message}",
                "Group not pasted",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void BuildCatalog(MapManagerInfo map)
    {
        _catalogItems.Clear();

        HashSet<int> usedPrototypeIds = map.TileInstances
            .Select(instance => instance.TileId)
            .ToHashSet();

        if (_tileAssets is not null)
        {
            foreach (TilePrototype prototype in map.TilePrototypes)
            {
                if (!usedPrototypeIds.Contains(prototype.Id) ||
                    !_tileAssets.TryGet(prototype.Path, out TileVisual? visual) ||
                    visual is null)
                {
                    continue;
                }

                _catalogItems.Add(new TileCatalogItem(prototype, visual));
            }
        }

        if (_mission?.EntityFile is not null)
        {
            foreach (EntityInstance actor in _mission.EntityFile.Entities
                         .Where(entity =>
                             entity.ClassName is not ("SpawnPoint" or "WayPoint") &&
                             !string.IsNullOrWhiteSpace(entity.EntityPath) &&
                             !string.IsNullOrWhiteSpace(entity.SpritePath))
                         .GroupBy(
                             entity => $"{entity.ClassName}|{entity.EntityPath}",
                             StringComparer.OrdinalIgnoreCase)
                         .Select(group => group.First()))
            {
                SpriteVisual? visual = null;
                int? sequenceIndex = actor.ClassName is "Door" or "RotatingDoor"
                    ? actor.ObjectInfo.GetInt32Property("sequenceIndex")
                    : null;
                _spriteAssets?.TryGet(
                    actor.SpritePath,
                    actor.Direction,
                    sequenceIndex,
                    out visual);
                _catalogItems.Add(new EntityCatalogItem(
                    actor,
                    visual,
                    ResolveName(actor.DisplayName)));
            }
        }

        _catalogItems.Sort((left, right) =>
        {
            int category = CategoryOrder(left.Category).CompareTo(CategoryOrder(right.Category));
            return category != 0
                ? category
                : StringComparer.CurrentCultureIgnoreCase.Compare(left.Name, right.Name);
        });

        CatalogSearchBox.IsEnabled = true;
        CatalogCategoryBox.IsEnabled = true;
        CatalogList.IsEnabled = true;
        CatalogFilter_Changed(this, new RoutedEventArgs());
    }

    private void ClearCatalog()
    {
        _catalogItems.Clear();
        CatalogList.ItemsSource = null;
        CatalogSearchBox.IsEnabled = false;
        CatalogCategoryBox.IsEnabled = false;
        CatalogList.IsEnabled = false;
        CatalogHintText.Text = "Loading building pieces…";
    }

    private void RestoreVisibleHeight(int requestedHeight)
    {
        HeightSlider.Minimum = Viewport.MinimumWorldY;
        HeightSlider.Maximum = Viewport.MaximumWorldY;
        int height = Math.Clamp(requestedHeight, Viewport.MinimumWorldY, Viewport.MaximumWorldY);
        HeightSlider.Value = height;
        HeightSlider.IsEnabled = Viewport.MinimumWorldY != Viewport.MaximumWorldY;
        HeightValueText.Text = height.ToString();
        Viewport.SetVisibleMaximumHeight(height);
    }

    private void UpdateMapInfo()
    {
        if (_mission?.MapManager is null || _currentPath is null)
        {
            MapInfoText.Text = "—";
            return;
        }

        MapManagerInfo map = _mission.MapManager;
        MapInfoText.Text =
            $"{Path.GetFileName(_currentPath)}\n\n" +
            $"Prototypes: {map.TilePrototypes.Count:N0}\n" +
            $"Tiles:      {map.TileInstances.Count:N0}\n" +
            $"Entity:    {_mission.EntityFile?.Entities.Count ?? 0:N0}\n" +
            $"Regions:    {map.RegionCount:N0}" +
            (map.UnresolvedTileInstanceCount > 0
                ? $"\nUnknown records: {map.UnresolvedTileInstanceCount:N0}"
                : string.Empty);
    }

    private static int CategoryOrder(string category) => category switch
    {
        TileCategories.Floors => 0,
        TileCategories.Walls => 1,
        TileCategories.Objects => 2,
        TileCategories.Characters => 3,
        TileCategories.Roofs => 4,
        _ => 5
    };

    private static string GetCatalogSearchPath(ICatalogItem item) => item switch
    {
        TileCatalogItem tile => tile.Prototype.Path,
        EntityCatalogItem entity => entity.SourceEntity.EntityPath,
        _ => string.Empty
    };

    private static string GetFriendlyEntityType(string className) => className switch
    {
        "Actor" => "Character",
        "Vehicle" => "Vehicle",
        "SpawnPoint" => "Spawn point",
        "WayPoint" => "Navigation point",
        "Container" => "Container",
        "Door" or "RotatingDoor" => "Door or gate",
        "Light" => "Light",
        "Trap" or "TrapTrigger" => "Trap",
        _ => className
    };

    private string? ResolveEntityDefinitionPath(string entityPath)
    {
        if (_coreDirectory is null || string.IsNullOrWhiteSpace(entityPath))
            return null;

        string normalized = entityPath
            .Replace('/', Path.DirectorySeparatorChar)
            .Replace('\\', Path.DirectorySeparatorChar)
            .TrimStart(Path.DirectorySeparatorChar);
        string[] candidates = normalized.StartsWith(
                $"entities{Path.DirectorySeparatorChar}",
                StringComparison.OrdinalIgnoreCase)
            ?
            [
                Path.Combine(_coreDirectory, normalized),
                Path.Combine(_coreDirectory, "entities_0", normalized)
            ]
            :
            [
                Path.Combine(_coreDirectory, "entities", normalized),
                Path.Combine(_coreDirectory, "entities_0", "entities", normalized),
                Path.Combine(_coreDirectory, normalized)
            ];

        return candidates.FirstOrDefault(File.Exists);
    }

    private static string? FindCoreDirectory(string missionPath)
    {
        DirectoryInfo? directory = new FileInfo(missionPath).Directory;

        while (directory is not null)
        {
            if (directory.Name.Equals("core", StringComparison.OrdinalIgnoreCase) &&
                (Directory.Exists(Path.Combine(directory.FullName, "tiles_0")) ||
                 File.Exists(Path.Combine(directory.FullName, "tiles_0.bos"))))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        return null;
    }
}

public sealed record InventorySlotItem(
    int OwnerIndex,
    string ReferenceName,
    int TargetIndex,
    string SlotName,
    string ItemName,
    string Description,
    int Price,
    int Quantity,
    string Summary,
    ImageSource? Thumbnail);

internal sealed record GameInventoryDefinition(
    string DefinitionPath,
    string CatalogKey,
    string ClassName,
    string DisplayName,
    string SpritePath,
    int Price);

internal sealed record CopiedGroup(
    IReadOnlyList<CopiedTile> Tiles,
    IReadOnlyList<CopiedEntity> Entities);

internal sealed record CopiedTile(
    int PrototypeId,
    int WorldX,
    int WorldY,
    int WorldZ,
    int RegionIndex,
    int IndexInRegion);

internal sealed record CopiedEntity(
    int SourceIndex,
    float WorldX,
    float WorldY,
    float WorldZ);
