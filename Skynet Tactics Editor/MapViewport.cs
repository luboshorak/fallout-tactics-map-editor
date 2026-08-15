using FTFormats.Mis;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Skynet_Tactics_Editor;

public sealed class MapViewport : FrameworkElement
{
    private const int StructuralGridStep = 6;
    private static readonly Brush BackgroundBrush = CreateBrush(Color.FromRgb(28, 30, 32));
    private static readonly Brush SelectedBrush = CreateBrush(Color.FromArgb(90, 255, 193, 7));
    private static readonly Pen SelectedPen = CreatePen(Color.FromRgb(255, 205, 45), 2.0);
    private static readonly Pen HoverPen = CreatePen(Color.FromRgb(255, 224, 74), 2.25);
    private static readonly Brush SelectionBoxBrush = CreateBrush(Color.FromArgb(42, 255, 193, 7));
    private static readonly Pen SelectionBoxPen = CreatePen(Color.FromRgb(255, 205, 45), 1.5);
    private static readonly Pen[] TilePens = CreateTilePens();
    private static readonly Brush ActorBrush = CreateBrush(Color.FromRgb(86, 177, 105));
    private static readonly Brush SpawnBrush = CreateBrush(Color.FromRgb(57, 183, 213));
    private static readonly Brush EntryFieldBrush = CreateBrush(Color.FromArgb(90, 43, 205, 238));
    private static readonly Pen EntryFieldPen = CreatePen(Color.FromRgb(74, 220, 247), 2.0);
    private static readonly Brush ExitFieldBrush = CreateBrush(Color.FromArgb(82, 70, 229, 137));
    private static readonly Pen ExitFieldPen = CreatePen(Color.FromRgb(92, 242, 153), 1.5);
    private static readonly Brush WaypointBrush = CreateBrush(Color.FromRgb(236, 158, 55));
    private static readonly Brush EntityBrush = CreateBrush(Color.FromRgb(175, 111, 190));
    private static readonly Pen EntityOutlinePen = CreatePen(Color.FromArgb(230, 20, 22, 24), 1.25);
    private static readonly Regex DirectionTokenRegex = new(
        @"(?i)(?<=_)(NW|NE|SE|SW)(?=_|\.til$)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly string[] DirectionOrder = ["NW", "NE", "SE", "SW"];

    private MapManagerInfo? _map;
    private EntityFileInfo? _entityFile;
    private TileAssetCache? _tileAssets;
    private SpriteAssetCache? _spriteAssets;
    private TileInstance[] _drawOrder = [];
    private TileInstance[] _exitTiles = [];
    private readonly Dictionary<(int Y, int X, int Z), List<TileInstance>> _surfaceGrid = [];
    private int[] _surfaceHeights = [];
    private int _defaultSurfaceY;
    private TileInstance? _selectedInstance;
    private EntityInstance? _selectedEntity;
    private TileInstance? _hoveredInstance;
    private EntityInstance? _hoveredEntity;
    private readonly HashSet<TileInstance> _selectedInstances = [];
    private readonly HashSet<EntityInstance> _selectedEntities = [];
    private Point _projectedCenter;
    private Rect _projectedBounds;
    private Vector _pan;
    private double _scale = 1.0;
    private bool _fitRequested;
    private bool _isPanning;
    private bool _isDraggingTile;
    private bool _isDraggingEntity;
    private bool _isBoxSelecting;
    private bool _isExitFieldSelection;
    private bool _boxSelectionAdds;
    private MouseButton? _panButton;
    private MouseButton? _manipulationButton;
    private Point _lastMousePosition;
    private Point _boxSelectionStart;
    private Point _boxSelectionEnd;
    private Point _tileDragStart;
    private int _tileDragAppliedX;
    private int _tileDragAppliedZ;
    private int? _structuralDragAnchorX;
    private int? _structuralDragAnchorZ;
    private double _entityDragAppliedX;
    private double _entityDragAppliedZ;
    private int _visibleMaxY = int.MaxValue;
    private TilePrototype? _placementPrototype;
    private EntityInstance? _placementEntitySource;
    private bool _hasPlacementPreview;
    private bool _repeatPlacement = true;
    private int _placementWorldX;
    private int _placementWorldY;
    private int _placementWorldZ;
    private int? _placementRegionIndex;
    private float _placementEntityWorldX;
    private float _placementEntityWorldY;
    private float _placementEntityWorldZ;
    private int _viewQuarterTurns;
    private bool _showActors = true;
    private bool _showGameEntities = true;
    private bool _showGuideEntities;
    private bool _showMapFields = true;
    private HashSet<int> _vehicleOccupantIndices = [];
    private readonly List<RenderHit> _renderHitOrder = [];
    private SceneElement[] _cachedSceneOrder = [];
    private SceneCacheKey? _sceneCacheKey;
    private int _sceneRevision;

    public MapViewport()
    {
        Focusable = true;
        ClipToBounds = true;
        Cursor = Cursors.Arrow;
    }

    public event EventHandler? SelectionChanged;

    public event EventHandler? MapModified;

    public event EventHandler? EditStarted;

    public event EventHandler? EditCompleted;

    public event EventHandler<TilePlacementRequestedEventArgs>? PlacementRequested;

    public event EventHandler<EntityPlacementRequestedEventArgs>? EntityPlacementRequested;

    public event EventHandler? PlacementCancelled;

    public event EventHandler? RotationUnavailable;

    public event Action<string>? StatusMessage;

    public MapManagerInfo? Map
    {
        get => _map;
        set => SetMap(value, preserveView: false);
    }

    public TileInstance? SelectedInstance => _selectedInstance;

    public EntityInstance? SelectedEntity => _selectedEntity;

    public IReadOnlyCollection<TileInstance> SelectedInstances => _selectedInstances;

    public IReadOnlyCollection<EntityInstance> SelectedEntities => _selectedEntities;

    public int SelectedCount => _selectedInstances.Count + _selectedEntities.Count;

    public bool IsExitFieldSelection => _isExitFieldSelection;

    public EntityFileInfo? EntityFile
    {
        get => _entityFile;
        set
        {
            _entityFile = value;
            RefreshVehicleOccupants();
            InvalidateSceneOrder();
            _selectedEntity = null;
            _selectedEntities.Clear();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
            InvalidateVisual();
        }
    }

    public bool IsPlacing => _placementPrototype is not null || _placementEntitySource is not null;

    public bool IsRepeatPlacement => _repeatPlacement;

    public int MinimumWorldY { get; private set; }

    public int MaximumWorldY { get; private set; }

    public int RecommendedMaxWorldY { get; private set; }

    public TileAssetCache? TileAssets
    {
        get => _tileAssets;
        set
        {
            _tileAssets = value;
            InvalidateSceneOrder();
            InvalidateVisual();
        }
    }

    public SpriteAssetCache? SpriteAssets
    {
        get => _spriteAssets;
        set
        {
            _spriteAssets = value;
            InvalidateSceneOrder();
            InvalidateVisual();
        }
    }

    public Func<string, string>? DisplayNameResolver { get; set; }

    public void RefreshTextures()
    {
        RefreshDrawOrder();
        InvalidateSceneOrder();
        InvalidateVisual();
    }

    public void SelectEntity(int entityIndex)
    {
        _isExitFieldSelection = false;
        _selectedInstance = null;
        _selectedInstances.Clear();
        _selectedEntity = _entityFile?.Entities.FirstOrDefault(entity => entity.Index == entityIndex);
        _selectedEntities.Clear();

        if (_selectedEntity is not null)
            _selectedEntities.Add(_selectedEntity);

        SelectionChanged?.Invoke(this, EventArgs.Empty);
        InvalidateVisual();
    }

    public void SelectItems(
        IEnumerable<(int RegionIndex, int IndexInRegion)> tiles,
        IEnumerable<int> entityIndices)
    {
        ArgumentNullException.ThrowIfNull(tiles);
        ArgumentNullException.ThrowIfNull(entityIndices);
        HashSet<(int RegionIndex, int IndexInRegion)> tileKeys = tiles.ToHashSet();
        HashSet<int> entityKeys = entityIndices.ToHashSet();
        _isExitFieldSelection = false;
        _selectedInstances.Clear();
        _selectedEntities.Clear();

        foreach (TileInstance tile in _drawOrder.Where(tile =>
                     tileKeys.Contains((tile.RegionIndex, tile.IndexInRegion))))
        {
            _selectedInstances.Add(tile);
        }

        if (_entityFile is not null)
        {
            foreach (EntityInstance entity in _entityFile.Entities.Where(entity =>
                         entityKeys.Contains(entity.Index)))
            {
                _selectedEntities.Add(entity);
            }
        }

        _selectedEntity = _selectedEntities.LastOrDefault();
        _selectedInstance = _selectedEntity is null
            ? _selectedInstances.LastOrDefault()
            : null;
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        InvalidateVisual();
    }

    public void SetMap(MapManagerInfo? value, bool preserveView)
    {
        Point previousCenter = _projectedCenter;
        int previousVisibleHeight = _visibleMaxY;
        bool hadMap = _map is not null && !_projectedBounds.IsEmpty;
        _map = value;
        _isExitFieldSelection = false;
        _selectedInstance = null;
        _selectedInstances.Clear();
        RefreshDrawOrder();
        MinimumWorldY = _drawOrder.Length == 0 ? 0 : _drawOrder.Min(instance => instance.WorldY);
        MaximumWorldY = _drawOrder.Length == 0 ? 0 : _drawOrder.Max(instance => instance.WorldY);
        RecommendedMaxWorldY = GetRecommendedMaximumHeight();
        _visibleMaxY = preserveView
            ? Math.Clamp(previousVisibleHeight, MinimumWorldY, MaximumWorldY)
            : RecommendedMaxWorldY;
        CalculateBounds();

        if (preserveView && hadMap && !_projectedBounds.IsEmpty)
        {
            _pan += (_projectedCenter - previousCenter) * _scale;
            _fitRequested = false;
        }
        else
        {
            _fitRequested = true;
        }

        SelectionChanged?.Invoke(this, EventArgs.Empty);
        InvalidateVisual();
    }

    public void SetVisibleMaximumHeight(int value)
    {
        value = Math.Clamp(value, MinimumWorldY, MaximumWorldY);

        if (_visibleMaxY == value)
            return;

        _visibleMaxY = value;
        InvalidateSceneOrder();

        bool selectionChanged = _selectedInstances.RemoveWhere(item => item.WorldY > _visibleMaxY) > 0;
        selectionChanged |= _selectedEntities.RemoveWhere(item => item.WorldY > _visibleMaxY) > 0;

        if (_selectedInstance is not null && !_selectedInstances.Contains(_selectedInstance))
            _selectedInstance = _selectedInstances.LastOrDefault();

        if (_selectedEntity is not null && !_selectedEntities.Contains(_selectedEntity))
            _selectedEntity = _selectedEntities.LastOrDefault();

        if (selectionChanged)
        {
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }

        Point previousCenter = _projectedCenter;
        CalculateBounds();
        _pan += (_projectedCenter - previousCenter) * _scale;
        _fitRequested = false;
        InvalidateVisual();
    }

    public void FitMap()
    {
        _fitRequested = true;
        InvalidateVisual();
    }

    public void RotateViewLeft()
    {
        RotateView(-1);
    }

    public void RotateViewRight()
    {
        RotateView(1);
    }

    private void RotateView(int steps)
    {
        if (steps == 0)
            return;

        (double focusX, double focusY, double focusZ) = GetWorldPointAtViewportCenter();
        _viewQuarterTurns = ((_viewQuarterTurns + steps) % 4 + 4) % 4;
        RefreshDrawOrder();
        CalculateBounds();

        if (!_projectedBounds.IsEmpty)
        {
            Point rotatedFocus = Project(focusX, focusY, focusZ);
            _pan = new Vector(
                (_projectedCenter.X - rotatedFocus.X) * _scale,
                (_projectedCenter.Y - rotatedFocus.Y) * _scale);
        }

        if (_spriteAssets is not null && _entityFile is not null)
        {
            foreach (EntityInstance entity in _entityFile.Entities.Where(IsEntityLayerVisible))
                _spriteAssets.EnsureLoaded(
                    entity.SpritePath,
                    GetViewDirection(entity),
                    GetSpriteSequenceIndex(entity));
        }

        _fitRequested = false;
        InvalidateVisual();
    }

    public void SetEntityVisibility(bool actors, bool gameEntities, bool guides)
    {
        _showActors = actors;
        _showGameEntities = gameEntities;
        _showGuideEntities = guides;
        InvalidateSceneOrder();

        bool removedSelection = _selectedEntities.RemoveWhere(entity => !IsEntityLayerVisible(entity)) > 0;

        if (_selectedEntity is not null && !_selectedEntities.Contains(_selectedEntity))
        {
            _selectedEntity = _selectedEntities.LastOrDefault();
            removedSelection = true;
        }

        if (removedSelection)
            SelectionChanged?.Invoke(this, EventArgs.Empty);

        InvalidateVisual();
    }

    public void SetMapFieldsVisibility(bool visible)
    {
        if (_showMapFields == visible)
            return;

        _showMapFields = visible;
        InvalidateVisual();
    }

    public void BeginPlacement(TilePrototype prototype, bool repeat = true)
    {
        ArgumentNullException.ThrowIfNull(prototype);
        _placementPrototype = prototype;
        _placementEntitySource = null;
        _repeatPlacement = repeat;
        _selectedInstance = null;
        _selectedEntity = null;
        _selectedInstances.Clear();
        _selectedEntities.Clear();
        _hasPlacementPreview = false;
        Cursor = Cursors.Cross;
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        InvalidateVisual();
    }

    public void BeginEntityPlacement(EntityInstance sourceEntity, bool repeat = true)
    {
        ArgumentNullException.ThrowIfNull(sourceEntity);
        _placementEntitySource = sourceEntity;
        _placementPrototype = null;
        _repeatPlacement = repeat;
        _selectedInstance = null;
        _selectedEntity = null;
        _selectedInstances.Clear();
        _selectedEntities.Clear();
        _hasPlacementPreview = false;
        Cursor = Cursors.Cross;
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        InvalidateVisual();
    }

    public void PreviewPlacementAt(Point screenPosition)
    {
        UpdatePlacementPreview(ScreenToMap(screenPosition));
    }

    public bool CommitPlacementAt(Point screenPosition)
    {
        if (!IsPlacing)
            return false;

        UpdatePlacementPreview(ScreenToMap(screenPosition));
        return RequestCurrentPlacement();
    }

    public void CancelPlacement()
    {
        if (!IsPlacing)
            return;

        _placementPrototype = null;
        _placementEntitySource = null;
        _hasPlacementPreview = false;
        _repeatPlacement = true;
        Cursor = Cursors.Arrow;
        PlacementCancelled?.Invoke(this, EventArgs.Empty);
        InvalidateVisual();
    }

    public void MoveSelection(int deltaX, int deltaZ)
    {
        if (SelectedCount == 0)
            return;

        EditStarted?.Invoke(this, EventArgs.Empty);

        if (_isExitFieldSelection)
        {
            MoveExitField(
                checked(deltaX * StructuralGridStep),
                checked(deltaZ * StructuralGridStep));
            EditCompleted?.Invoke(this, EventArgs.Empty);
            return;
        }

        bool structural = _selectedInstances.Any(instance =>
            _map is not null &&
            TileCategories.UsesStructuralGrid(_map.TilePrototypes[instance.TileId].Path));
        int effectiveX = structural ? checked(deltaX * StructuralGridStep) : deltaX;
        int effectiveZ = structural ? checked(deltaZ * StructuralGridStep) : deltaZ;

        foreach (TileInstance instance in _selectedInstances)
            instance.MoveWorld(effectiveX, 0, effectiveZ);

        foreach (EntityInstance entity in _selectedEntities)
            entity.MoveWorld(effectiveX, 0, effectiveZ);

        if (_selectedInstances.Count > 0)
            RefreshDrawOrder();
        else
            InvalidateSceneOrder();
        CalculateBounds();
        MapModified?.Invoke(this, EventArgs.Empty);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        InvalidateVisual();
        EditCompleted?.Invoke(this, EventArgs.Empty);
    }

    public void ClearSelection()
    {
        if (SelectedCount == 0)
            return;

        _selectedInstance = null;
        _selectedEntity = null;
        _isExitFieldSelection = false;
        _selectedInstances.Clear();
        _selectedEntities.Clear();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        InvalidateVisual();
    }

    public void RotateSelectedLeft() => RotateSelected(-1);

    public void RotateSelectedRight() => RotateSelected(1);

    private void RotateSelected(int rotationStep)
    {
        if (SelectedCount != 1)
            return;

        EditStarted?.Invoke(this, EventArgs.Empty);
        RotateSelection(rotationStep);
        EditCompleted?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        drawingContext.DrawRectangle(BackgroundBrush, null, new Rect(RenderSize));

        if (_map is null || _drawOrder.Length == 0 || ActualWidth <= 0 || ActualHeight <= 0)
            return;

        if (_fitRequested)
        {
            ApplyFit();
            _fitRequested = false;
        }

        Rect viewport = GetLogicalViewportBounds();
        bool drawDetails = _scale >= 0.42;
        _renderHitOrder.Clear();

        EntityInstance[] visibleEntities = _entityFile?.Entities
            .Where(entity =>
                entity.WorldY <= _visibleMaxY &&
                IsEntityLayerVisible(entity) &&
                !_vehicleOccupantIndices.Contains(entity.Index) &&
                IsEntityOnScreen(entity, viewport))
            .ToArray() ?? [];
        TileInstance[] visibleTiles = _drawOrder
            .Where(instance => IsInstanceVisible(instance) && IsTileOnScreen(instance, viewport))
            .ToArray();
        double pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        DrawSceneContents(
            drawingContext,
            visibleTiles,
            visibleEntities,
            viewport,
            drawDetails,
            pixelsPerDip);


        DrawMapFields(drawingContext, viewport, pixelsPerDip);

        DrawPlacementPreview(drawingContext);

        DrawHoverHighlight(drawingContext);

        if (_isBoxSelecting)
        {
            drawingContext.DrawRectangle(
                SelectionBoxBrush,
                SelectionBoxPen,
                GetSelectionBox());
        }
    }

    private void DrawSceneContents(
        DrawingContext drawingContext,
        TileInstance[] tiles,
        EntityInstance[] entities,
        Rect viewport,
        bool drawDetails,
        double pixelsPerDip)
    {
        var key = new SceneCacheKey(
            _sceneRevision,
            _viewQuarterTurns,
            _visibleMaxY,
            _scale,
            _pan.X,
            _pan.Y,
            ActualWidth,
            ActualHeight,
            tiles.Length,
            entities.Length);

        if (_sceneCacheKey != key)
        {
            var elements = new List<SceneElement>(tiles.Length + entities.Length);

            foreach (TileInstance tile in tiles)
            {
                elements.Add(new SceneElement(
                    tile,
                    null,
                    GetTileRenderBox(tile),
                    GetTileSortingBounds(tile),
                    elements.Count));
            }

            foreach (EntityInstance entity in entities)
            {
                elements.Add(new SceneElement(
                    null,
                    entity,
                    GetEntityRenderBox(entity),
                    GetEntitySortingBounds(entity),
                    elements.Count));
            }

            _cachedSceneOrder = SortSceneElements(elements).ToArray();
            _sceneCacheKey = key;
        }

        foreach (SceneElement element in _cachedSceneOrder)
        {
            if (element.Tile is TileInstance tile)
            {
                DrawTile(drawingContext, tile, viewport, drawDetails);
                _renderHitOrder.Add(new RenderHit(tile, null));
            }
            else if (element.Entity is EntityInstance entity)
            {
                DrawEntity(drawingContext, entity, pixelsPerDip);
                _renderHitOrder.Add(new RenderHit(null, entity));
            }
        }
    }

    private IReadOnlyList<SceneElement> SortSceneElements(IReadOnlyList<SceneElement> elements)
    {
        if (elements.Count < 2)
            return elements;

        const double cellSize = 128;
        int cellsX = Math.Max(1, (int)Math.Ceiling(ActualWidth / cellSize));
        int cellsY = Math.Max(1, (int)Math.Ceiling(ActualHeight / cellSize));
        var cells = new Dictionary<int, List<int>>();

        for (int index = 0; index < elements.Count; index++)
        {
            Rect bounds = elements[index].ScreenBounds;
            int minX = Math.Clamp((int)Math.Floor(Math.Max(0, bounds.Left) / cellSize), 0, cellsX - 1);
            int maxX = Math.Clamp((int)Math.Floor(Math.Max(0, Math.Min(ActualWidth - 0.001, bounds.Right)) / cellSize), 0, cellsX - 1);
            int minY = Math.Clamp((int)Math.Floor(Math.Max(0, bounds.Top) / cellSize), 0, cellsY - 1);
            int maxY = Math.Clamp((int)Math.Floor(Math.Max(0, Math.Min(ActualHeight - 0.001, bounds.Bottom)) / cellSize), 0, cellsY - 1);

            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    int cell = x + y * cellsX;

                    if (!cells.TryGetValue(cell, out List<int>? members))
                    {
                        members = [];
                        cells.Add(cell, members);
                    }

                    members.Add(index);
                }
            }
        }

        var comparedPairs = new HashSet<long>();
        var edges = new List<RenderEdge>();

        foreach (List<int> members in cells.Values)
        {
            for (int leftIndex = 0; leftIndex < members.Count; leftIndex++)
            {
                int left = members[leftIndex];

                for (int rightIndex = leftIndex + 1; rightIndex < members.Count; rightIndex++)
                {
                    int right = members[rightIndex];
                    int low = Math.Min(left, right);
                    int high = Math.Max(left, right);
                    long pair = ((long)low << 32) | (uint)high;

                    if (!comparedPairs.Add(pair) ||
                        !elements[left].ScreenBounds.IntersectsWith(elements[right].ScreenBounds))
                    {
                        continue;
                    }

                    int relation = CompareRenderBoxes(elements[left].Box, elements[right].Box);

                    if (relation < 0)
                        edges.Add(new RenderEdge(left, right, Math.Abs(relation) == 1));
                    else if (relation > 0)
                        edges.Add(new RenderEdge(right, left, Math.Abs(relation) == 1));
                }
            }
        }

        int[] order = TopologicalSort(elements, edges, includeWeakEdges: true, breakCycles: false);

        // The original renderer labels height-vs-footprint contradictions as weak.
        // If those weak edges form a cycle, discard them and keep the unambiguous
        // physical relations. This is the same cycle-recovery rule used by FreeFT.
        if (order.Length != elements.Count)
            order = TopologicalSort(elements, edges, includeWeakEdges: false, breakCycles: true);

        return order.Select(index => elements[index]).ToArray();
    }

    private static int[] TopologicalSort(
        IReadOnlyList<SceneElement> elements,
        IReadOnlyList<RenderEdge> edges,
        bool includeWeakEdges,
        bool breakCycles)
    {
        var outgoing = Enumerable.Range(0, elements.Count)
            .Select(_ => new List<int>())
            .ToArray();
        var indegree = new int[elements.Count];

        foreach (RenderEdge edge in edges)
        {
            if (!includeWeakEdges && edge.IsWeak)
                continue;

            outgoing[edge.Before].Add(edge.After);
            indegree[edge.After]++;
        }

        var queue = new PriorityQueue<int, (double Depth, int StableIndex)>();
        var emitted = new bool[elements.Count];

        for (int index = 0; index < elements.Count; index++)
        {
            if (indegree[index] == 0)
                queue.Enqueue(index, (elements[index].FallbackDepth, elements[index].StableIndex));
        }

        var result = new List<int>(elements.Count);

        while (result.Count < elements.Count)
        {
            if (queue.Count == 0)
            {
                if (!breakCycles)
                    break;

                int cycleBreak = Enumerable.Range(0, elements.Count)
                    .Where(index => !emitted[index])
                    .OrderBy(index => elements[index].FallbackDepth)
                    .ThenBy(index => elements[index].StableIndex)
                    .First();
                indegree[cycleBreak] = 0;
                queue.Enqueue(
                    cycleBreak,
                    (elements[cycleBreak].FallbackDepth, elements[cycleBreak].StableIndex));
            }

            int current = queue.Dequeue();

            if (emitted[current])
                continue;

            emitted[current] = true;
            result.Add(current);

            foreach (int next in outgoing[current])
            {
                if (emitted[next] || --indegree[next] != 0)
                    continue;

                queue.Enqueue(next, (elements[next].FallbackDepth, elements[next].StableIndex));
            }
        }

        return result.ToArray();
    }

    private Rect GetTileSortingBounds(TileInstance tile)
    {
        Rect bounds = GetBounds(GetScreenPolygon(tile));

        if (_tileAssets is not null &&
            TryGetViewTileVisual(tile, out TileVisual? visual) &&
            visual is not null)
        {
            bounds.Union(GetScreenImageBounds(tile, visual));
        }

        return bounds;
    }

    private Rect GetEntitySortingBounds(EntityInstance entity)
    {
        if (_spriteAssets is not null &&
            _spriteAssets.TryGet(
                entity.SpritePath,
                GetViewDirection(entity),
                GetSpriteSequenceIndex(entity),
                out SpriteVisual? sprite) &&
            sprite is not null)
        {
            return GetEntityImageBounds(entity, sprite);
        }

        Point center = ToScreen(Project(entity.WorldX, entity.WorldY, entity.WorldZ));
        return new Rect(center.X - 10, center.Y - 10, 20, 20);
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);

        if (sizeInfo.PreviousSize.Width <= 0 || sizeInfo.PreviousSize.Height <= 0)
            _fitRequested = true;
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();

        bool isPrimaryButton = e.ChangedButton is MouseButton.Left or MouseButton.Right;

        if (IsPlacing && isPrimaryButton)
        {
            UpdatePlacementPreview(GetMapPosition(e));
            RequestCurrentPlacement();
            e.Handled = true;
            return;
        }

        if (e.ChangedButton == MouseButton.Left &&
            Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            if (_isExitFieldSelection)
            {
                _isExitFieldSelection = false;
                _selectedInstance = null;
                _selectedInstances.Clear();
            }

            _isBoxSelecting = true;
            _boxSelectionAdds = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
            _boxSelectionStart = GetMapPosition(e);
            _boxSelectionEnd = _boxSelectionStart;
            CaptureMouse();
            Cursor = Cursors.Cross;
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        bool manipulate = isPrimaryButton &&
            Keyboard.Modifiers.HasFlag(ModifierKeys.Control);

        if (!manipulate && (isPrimaryButton || e.ChangedButton == MouseButton.Middle))
        {
            _isPanning = true;
            _panButton = e.ChangedButton;
            _lastMousePosition = GetMapPosition(e);
            CaptureMouse();
            Cursor = Cursors.Hand;
            e.Handled = true;
            return;
        }

        if (manipulate)
        {
            Point mapPosition = GetMapPosition(e);
            TryHitMapField(
                mapPosition,
                out TileInstance? hitExit,
                out EntityInstance? hitEntry);
            TileInstance? hitInstance = null;
            EntityInstance? hitEntity = null;

            if (hitExit is not null)
            {
                SelectConnectedExitField(hitExit);
                hitInstance = _selectedInstance;
            }
            else
            {
                if (_isExitFieldSelection)
                {
                    _selectedInstance = null;
                    _selectedInstances.Clear();
                    _selectedEntity = null;
                    _selectedEntities.Clear();
                }

                if (hitEntry is not null)
                    hitEntity = hitEntry;
                else
                    HitTestTopObject(mapPosition, out hitInstance, out hitEntity);

                _isExitFieldSelection = false;
            }

            if (hitEntity is not null)
            {
                _selectedEntity = hitEntity;
                _selectedInstance = null;
                _selectedEntities.Add(hitEntity);
            }
            else if (hitInstance is not null)
            {
                _selectedInstance = hitInstance;
                _selectedEntity = null;
                _selectedInstances.Add(hitInstance);
            }
            else
            {
                _selectedInstance = null;
                _selectedEntity = null;
                _selectedInstances.Clear();
                _selectedEntities.Clear();
                _isExitFieldSelection = false;
            }

            SelectionChanged?.Invoke(this, EventArgs.Empty);

            TileInstance? structuralAnchor = _selectedInstances.FirstOrDefault(instance =>
                _map is not null &&
                TileCategories.UsesStructuralGrid(_map.TilePrototypes[instance.TileId].Path));
            _structuralDragAnchorX = structuralAnchor?.WorldX;
            _structuralDragAnchorZ = structuralAnchor?.WorldZ;

            if (_selectedEntity is not null)
            {
                _isDraggingEntity = true;
                _manipulationButton = e.ChangedButton;
                _tileDragStart = mapPosition;
                _entityDragAppliedX = 0;
                _entityDragAppliedZ = 0;
                EditStarted?.Invoke(this, EventArgs.Empty);
                CaptureMouse();
                Cursor = Cursors.SizeAll;
            }
            else if (_selectedInstance is not null)
            {
                _isDraggingTile = true;
                _manipulationButton = e.ChangedButton;
                _tileDragStart = mapPosition;
                _tileDragAppliedX = 0;
                _tileDragAppliedZ = 0;
                EditStarted?.Invoke(this, EventArgs.Empty);
                CaptureMouse();
                Cursor = Cursors.SizeAll;
            }

            InvalidateVisual();
            e.Handled = true;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        if (_isBoxSelecting)
        {
            _boxSelectionEnd = GetMapPosition(e);
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        if (_isDraggingTile && _selectedInstance is not null)
        {
            Point dragPosition = GetMapPosition(e);
            Vector screenDelta = dragPosition - _tileDragStart;
            double projectedX = screenDelta.X / _scale;
            double projectedY = screenDelta.Y / _scale;
            (int snapX, int snapZ) = GetSnapSteps(_selectedInstance.TileId);
            (double rawWorldX, double rawWorldZ) = ProjectedDeltaToWorld(
                projectedX,
                projectedY);
            int worldX = _structuralDragAnchorX is not null
                ? SnapDelta(rawWorldX, StructuralGridStep)
                : SnapDelta(rawWorldX, snapX);
            int worldZ = _structuralDragAnchorZ is not null
                ? SnapDelta(rawWorldZ, StructuralGridStep)
                : SnapDelta(rawWorldZ, snapZ);
            int deltaX = worldX - _tileDragAppliedX;
            int deltaZ = worldZ - _tileDragAppliedZ;

            if (_isExitFieldSelection)
            {
                if (worldX != _tileDragAppliedX || worldZ != _tileDragAppliedZ)
                {
                    _tileDragAppliedX = worldX;
                    _tileDragAppliedZ = worldZ;
                    InvalidateVisual();
                }

                e.Handled = true;
                return;
            }

            if (deltaX != 0 || deltaZ != 0)
            {
                foreach (TileInstance instance in _selectedInstances)
                    instance.MoveWorld(deltaX, 0, deltaZ);

                foreach (EntityInstance entity in _selectedEntities)
                    entity.MoveWorld(deltaX, 0, deltaZ);

                RefreshDrawOrder();
                _tileDragAppliedX = worldX;
                _tileDragAppliedZ = worldZ;
                MapModified?.Invoke(this, EventArgs.Empty);
                SelectionChanged?.Invoke(this, EventArgs.Empty);
                InvalidateVisual();
            }

            e.Handled = true;
            return;
        }

        if (_isDraggingEntity && _selectedEntity is not null)
        {
            Point dragPosition = GetMapPosition(e);
            Vector screenDelta = dragPosition - _tileDragStart;
            double projectedX = screenDelta.X / _scale;
            double projectedY = screenDelta.Y / _scale;
            (double rawWorldX, double rawWorldZ) = ProjectedDeltaToWorld(
                projectedX,
                projectedY);
            double worldX = _structuralDragAnchorX is not null
                ? SnapDelta(rawWorldX, StructuralGridStep)
                : Math.Round(rawWorldX);
            double worldZ = _structuralDragAnchorZ is not null
                ? SnapDelta(rawWorldZ, StructuralGridStep)
                : Math.Round(rawWorldZ);
            float deltaX = (float)(worldX - _entityDragAppliedX);
            float deltaZ = (float)(worldZ - _entityDragAppliedZ);

            if (deltaX != 0 || deltaZ != 0)
            {
                foreach (EntityInstance entity in _selectedEntities)
                    entity.MoveWorld(deltaX, 0, deltaZ);

                foreach (TileInstance instance in _selectedInstances)
                    instance.MoveWorld((int)deltaX, 0, (int)deltaZ);

                if (_selectedInstances.Count > 0)
                    RefreshDrawOrder();
                else
                    InvalidateSceneOrder();

                _entityDragAppliedX = worldX;
                _entityDragAppliedZ = worldZ;
                MapModified?.Invoke(this, EventArgs.Empty);
                SelectionChanged?.Invoke(this, EventArgs.Empty);
                InvalidateVisual();
            }

            e.Handled = true;
            return;
        }

        if (IsPlacing && !_isPanning)
        {
            UpdatePlacementPreview(GetMapPosition(e));
            e.Handled = true;
            return;
        }

        if (!_isPanning)
        {
            UpdateHover(GetMapPosition(e));
            return;
        }

        Point position = GetMapPosition(e);
        _pan += position - _lastMousePosition;
        _lastMousePosition = position;
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        SetHoveredObject(null, null);
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);

        if (_isBoxSelecting && e.ChangedButton == MouseButton.Left)
        {
            _boxSelectionEnd = GetMapPosition(e);
            CompleteBoxSelection();
            _isBoxSelecting = false;
            ReleaseMouseCapture();
            Cursor = Cursors.Arrow;
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        if (_isDraggingTile && e.ChangedButton == _manipulationButton)
        {
            if (_isExitFieldSelection &&
                (_tileDragAppliedX != 0 || _tileDragAppliedZ != 0))
            {
                MoveExitField(_tileDragAppliedX, _tileDragAppliedZ);
            }

            _isDraggingTile = false;
            _manipulationButton = null;
            _structuralDragAnchorX = null;
            _structuralDragAnchorZ = null;
            ReleaseMouseCapture();
            Cursor = Cursors.Arrow;
            CalculateBounds();
            InvalidateVisual();
            EditCompleted?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
            return;
        }

        if (_isDraggingEntity && e.ChangedButton == _manipulationButton)
        {
            _isDraggingEntity = false;
            _manipulationButton = null;
            _structuralDragAnchorX = null;
            _structuralDragAnchorZ = null;
            ReleaseMouseCapture();
            Cursor = Cursors.Arrow;
            InvalidateVisual();
            EditCompleted?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
            return;
        }

        if (!_isPanning || e.ChangedButton != _panButton)
            return;

        _isPanning = false;
        _panButton = null;
        ReleaseMouseCapture();
        Cursor = Cursors.Arrow;
        e.Handled = true;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);

        if (_map is null)
            return;

        int rotationStep = e.Delta > 0 ? 1 : -1;

        Point mouse = GetMapPosition(e);
        bool pointerOverSelection = IsPointerOverSelection(mouse);
        bool rotateSelection = SelectedCount == 1 &&
            (_isDraggingEntity || _isDraggingTile ||
             Keyboard.Modifiers.HasFlag(ModifierKeys.Control) ||
             pointerOverSelection);

        if (rotateSelection)
        {
            bool ownsEdit = !_isDraggingEntity && !_isDraggingTile;

            if (ownsEdit)
                EditStarted?.Invoke(this, EventArgs.Empty);

            RotateSelection(rotationStep);

            if (ownsEdit)
                EditCompleted?.Invoke(this, EventArgs.Empty);

            e.Handled = true;
            return;
        }

        Point viewportCenter = new(ActualWidth / 2, ActualHeight / 2);
        Vector fromCenter = mouse - viewportCenter - _pan;
        double factor = e.Delta > 0 ? 1.2 : 1 / 1.2;
        double newScale = Math.Clamp(_scale * factor, 0.015, 30.0);
        double ratio = newScale / _scale;
        _pan += fromCenter - (fromCenter * ratio);
        _scale = newScale;
        InvalidateVisual();
        e.Handled = true;
    }

    private void RotateSelection(int rotationStep)
    {
        if (SelectedCount != 1)
            return;

        bool changed = false;
        bool unavailable = false;

        foreach (EntityInstance entity in _selectedEntities)
        {
            changed |= entity.Rotate(rotationStep);
            _spriteAssets?.EnsureLoaded(
                entity.SpritePath,
                GetViewDirection(entity),
                GetSpriteSequenceIndex(entity));
        }

        foreach (TileInstance instance in _selectedInstances)
        {
            TilePrototype? rotated = FindRotatedPrototype(instance, rotationStep);

            if (rotated is null)
            {
                unavailable = true;
                continue;
            }

            instance.ChangePrototype(rotated);
            changed = true;
        }

        if (_selectedInstances.Count > 0)
        {
            RefreshDrawOrder();
            CalculateBounds();
        }

        if (changed)
        {
            InvalidateSceneOrder();
            MapModified?.Invoke(this, EventArgs.Empty);
            SelectionChanged?.Invoke(this, EventArgs.Empty);
            InvalidateVisual();
        }

        if (unavailable)
            RotationUnavailable?.Invoke(this, EventArgs.Empty);
    }

    private void CompleteBoxSelection()
    {
        Rect selectionBox = GetSelectionBox();
        _isExitFieldSelection = false;

        if (!_boxSelectionAdds)
        {
            _selectedInstances.Clear();
            _selectedEntities.Clear();
        }

        if (selectionBox.Width >= 3 || selectionBox.Height >= 3)
        {
            foreach (TileInstance instance in _drawOrder)
            {
                if (IsInstanceVisible(instance) &&
                    selectionBox.Contains(GetTileSelectionPoint(instance)))
                {
                    _selectedInstances.Add(instance);
                }
            }

            if (_entityFile is not null)
            {
                foreach (EntityInstance entity in _entityFile.Entities)
                {
                    if (entity.WorldY <= _visibleMaxY &&
                        IsEntityLayerVisible(entity) &&
                        !_vehicleOccupantIndices.Contains(entity.Index) &&
                        selectionBox.Contains(GetEntitySelectionPoint(entity)))
                    {
                        _selectedEntities.Add(entity);
                    }
                }
            }
        }

        _selectedEntity = _selectedEntities.LastOrDefault();
        _selectedInstance = _selectedEntity is null
            ? _selectedInstances.LastOrDefault()
            : null;
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private Rect GetSelectionBox()
    {
        return new Rect(
            new Point(
                Math.Min(_boxSelectionStart.X, _boxSelectionEnd.X),
                Math.Min(_boxSelectionStart.Y, _boxSelectionEnd.Y)),
            new Point(
                Math.Max(_boxSelectionStart.X, _boxSelectionEnd.X),
                Math.Max(_boxSelectionStart.Y, _boxSelectionEnd.Y)));
    }

    private Point GetTileSelectionPoint(TileInstance instance)
    {
        Point[] polygon = GetScreenPolygon(instance);
        return new Point(
            polygon.Average(point => point.X),
            polygon.Average(point => point.Y));
    }

    private Point GetEntitySelectionPoint(EntityInstance entity)
    {
        if (_spriteAssets is not null &&
            _spriteAssets.TryGet(
                entity.SpritePath,
                GetViewDirection(entity),
                GetSpriteSequenceIndex(entity),
                out SpriteVisual? sprite) &&
            sprite is not null)
        {
            Rect bounds = GetEntityImageBounds(entity, sprite);
            return new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
        }

        return ToScreen(Project(entity.WorldX, entity.WorldY, entity.WorldZ));
    }

    private bool IsPointerOverSelection(Point position)
    {
        if (_selectedEntities.Any(entity => HitTestEntity(entity, position)))
            return true;

        foreach (TileInstance instance in _selectedInstances)
        {
            if (_map is not null && _tileAssets is not null &&
                TryGetViewTileVisual(instance, out TileVisual? visual) &&
                visual is not null)
            {
                Rect imageBounds = GetScreenImageBounds(instance, visual);

                if (imageBounds.Contains(position))
                {
                    int pixelX = (int)((position.X - imageBounds.Left) / _scale);
                    int pixelY = (int)((position.Y - imageBounds.Top) / _scale);

                    if (visual.IsOpaque(pixelX, pixelY))
                        return true;
                }
            }

            if (ContainsPoint(GetScreenPolygon(instance), position))
                return true;
        }

        return false;
    }

    private void UpdateHover(Point position)
    {
        if (IsPlacing || _isPanning || _isDraggingTile || _isDraggingEntity || _isBoxSelecting)
        {
            SetHoveredObject(null, null);
            return;
        }

        TryHitMapField(
            position,
            out TileInstance? fieldTile,
            out EntityInstance? fieldEntity);
        TileInstance? tile = fieldTile;
        EntityInstance? entity = fieldEntity;

        if (tile is null && entity is null)
            HitTestTopObject(position, out tile, out entity);

        SetHoveredObject(tile, entity);
    }

    private void HitTestTopObject(
        Point position,
        out TileInstance? hitTile,
        out EntityInstance? hitEntity)
    {
        hitTile = null;
        hitEntity = null;

        for (int index = _renderHitOrder.Count - 1; index >= 0; index--)
        {
            RenderHit hit = _renderHitOrder[index];

            if (hit.Entity is not null && HitTestEntity(hit.Entity, position))
            {
                hitEntity = hit.Entity;
                return;
            }

            if (hit.Tile is not null && HitTestTile(hit.Tile, position))
            {
                hitTile = hit.Tile;
                return;
            }
        }
    }

    private bool TryHitMapField(
        Point position,
        out TileInstance? hitExit,
        out EntityInstance? hitEntry)
    {
        hitExit = null;
        hitEntry = null;

        if (!_showMapFields)
            return false;

        if (_entityFile is not null)
        {
            foreach (EntityInstance spawn in _entityFile.Entities
                         .Where(entity =>
                             entity.ClassName == "SpawnPoint" &&
                             entity.WorldY <= _visibleMaxY)
                         .Reverse())
            {
                Point center = ToScreen(Project(spawn.WorldX, spawn.WorldY, spawn.WorldZ));
                double radius = Math.Clamp(9 * _scale, 8, 22) + 5;

                if ((position - center).LengthSquared <= radius * radius)
                {
                    hitEntry = spawn;
                    return true;
                }
            }
        }

        foreach (TileInstance tile in _exitTiles.Reverse())
        {
            if (tile.IsExit &&
                IsInstanceVisible(tile) &&
                ContainsPoint(GetScreenPolygon(tile), position))
            {
                hitExit = tile;
                return true;
            }
        }

        return false;
    }

    private void SelectConnectedExitField(TileInstance seed)
    {
        _selectedInstances.Clear();
        _selectedEntities.Clear();
        var pending = new Queue<TileInstance>();
        pending.Enqueue(seed);

        while (pending.TryDequeue(out TileInstance? current))
        {
            if (!_selectedInstances.Add(current))
                continue;

            foreach (TileInstance candidate in _exitTiles)
            {
                if (!_selectedInstances.Contains(candidate) &&
                    ExitTilesTouch(current, candidate))
                {
                    pending.Enqueue(candidate);
                }
            }
        }

        _isExitFieldSelection = true;
        _selectedInstance = seed;
        _selectedEntity = null;
    }

    private static bool ExitTilesTouch(TileInstance left, TileInstance right)
    {
        if (!right.IsExit || left.WorldY != right.WorldY)
            return false;

        int leftMaxX = left.WorldX + Math.Max(1, left.SizeX);
        int leftMaxZ = left.WorldZ + Math.Max(1, left.SizeZ);
        int rightMaxX = right.WorldX + Math.Max(1, right.SizeX);
        int rightMaxZ = right.WorldZ + Math.Max(1, right.SizeZ);
        bool overlapX = left.WorldX < rightMaxX && right.WorldX < leftMaxX;
        bool overlapZ = left.WorldZ < rightMaxZ && right.WorldZ < leftMaxZ;
        bool touchesAlongX = (leftMaxX == right.WorldX || rightMaxX == left.WorldX) && overlapZ;
        bool touchesAlongZ = (leftMaxZ == right.WorldZ || rightMaxZ == left.WorldZ) && overlapX;
        return overlapX && overlapZ || touchesAlongX || touchesAlongZ;
    }

    private bool MoveExitField(int deltaX, int deltaZ)
    {
        if (_map is null || !_isExitFieldSelection || deltaX == 0 && deltaZ == 0)
            return false;

        TileInstance[] sources = _selectedInstances.Where(tile => tile.IsExit).ToArray();

        if (sources.Length == 0)
            return false;

        HashSet<TileInstance> sourceSet = sources.ToHashSet();
        var usedTargets = new HashSet<TileInstance>();
        var targets = new List<TileInstance>(sources.Length);

        foreach (TileInstance source in sources)
        {
            int targetX = checked(source.WorldX + deltaX);
            int targetZ = checked(source.WorldZ + deltaZ);
            TileInstance? target = _map.TileInstances
                .Where(candidate =>
                    !usedTargets.Contains(candidate) &&
                    (!candidate.IsExit || sourceSet.Contains(candidate)) &&
                    candidate.WorldX == targetX &&
                    candidate.WorldY == source.WorldY &&
                    candidate.WorldZ == targetZ &&
                    candidate.SizeX == source.SizeX &&
                    candidate.SizeZ == source.SizeZ &&
                    IsSurfaceTile(candidate))
                .OrderByDescending(candidate => candidate.TileId == source.TileId)
                .FirstOrDefault();

            if (target is null)
            {
                StatusMessage?.Invoke(
                    "The exit field was not moved: every destination cell must contain a matching floor tile.");
                InvalidateVisual();
                return false;
            }

            usedTargets.Add(target);
            targets.Add(target);
        }

        foreach (TileInstance source in sources)
            source.SetExit(false);

        foreach (TileInstance target in targets)
            target.SetExit(true);

        _selectedInstances.Clear();

        foreach (TileInstance target in targets)
            _selectedInstances.Add(target);

        _selectedInstance = targets.LastOrDefault();
        _selectedEntity = null;
        _tileDragAppliedX = 0;
        _tileDragAppliedZ = 0;
        RefreshDrawOrder();
        MapModified?.Invoke(this, EventArgs.Empty);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        StatusMessage?.Invoke(
            $"Moved an exit field containing {targets.Count:N0} cells. The floor tiles themselves were left in place.");
        InvalidateVisual();
        return true;
    }

    private bool HitTestTile(TileInstance instance, Point position)
    {
        if (_tileAssets is not null &&
            TryGetViewTileVisual(instance, out TileVisual? visual) &&
            visual is not null)
        {
            Rect imageBounds = GetScreenImageBounds(instance, visual);

            if (imageBounds.Contains(position))
            {
                int pixelX = (int)((position.X - imageBounds.Left) / _scale);
                int pixelY = (int)((position.Y - imageBounds.Top) / _scale);

                if (visual.IsOpaque(pixelX, pixelY))
                    return true;
            }
        }

        return ContainsPoint(GetScreenPolygon(instance), position);
    }

    private void SetHoveredObject(TileInstance? tile, EntityInstance? entity)
    {
        if (ReferenceEquals(_hoveredInstance, tile) && ReferenceEquals(_hoveredEntity, entity))
            return;

        _hoveredInstance = tile;
        _hoveredEntity = entity;
        InvalidateVisual();
    }

    private void DrawHoverHighlight(DrawingContext drawingContext)
    {
        if (_hoveredInstance is not null &&
            IsInstanceVisible(_hoveredInstance) &&
            !_selectedInstances.Contains(_hoveredInstance))
        {
            DrawPolygon(drawingContext, GetScreenPolygon(_hoveredInstance), null, HoverPen);
        }

        if (_hoveredEntity is null ||
            _selectedEntities.Contains(_hoveredEntity) ||
            _hoveredEntity.WorldY > _visibleMaxY ||
            !IsEntityLayerVisible(_hoveredEntity) &&
            !(_showMapFields && _hoveredEntity.ClassName == "SpawnPoint"))
        {
            return;
        }

        if (_spriteAssets is not null &&
            _spriteAssets.TryGet(
                _hoveredEntity.SpritePath,
                GetViewDirection(_hoveredEntity),
                GetSpriteSequenceIndex(_hoveredEntity),
                out SpriteVisual? sprite) &&
            sprite is not null)
        {
            Rect bounds = GetEntityImageBounds(_hoveredEntity, sprite);
            drawingContext.DrawRoundedRectangle(null, HoverPen, bounds, 5, 5);
            return;
        }

        Point center = ToScreen(Project(
            _hoveredEntity.WorldX,
            _hoveredEntity.WorldY,
            _hoveredEntity.WorldZ));
        drawingContext.DrawEllipse(null, HoverPen, center, 10, 10);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (e.Key == Key.Escape && IsPlacing)
        {
            CancelPlacement();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape && _isBoxSelecting)
        {
            _isBoxSelecting = false;
            ReleaseMouseCapture();
            Cursor = Cursors.Arrow;
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape && SelectedCount > 0)
        {
            ClearSelection();
            e.Handled = true;
            return;
        }

        (int dx, int dz) = e.Key switch
        {
            Key.Left => (-1, 0),
            Key.Right => (1, 0),
            Key.Up => (0, -1),
            Key.Down => (0, 1),
            _ => (0, 0)
        };

        if (dx == 0 && dz == 0)
            return;

        MoveSelection(dx, dz);
        e.Handled = true;
    }

    private void CalculateBounds()
    {
        if (_drawOrder.Length == 0)
        {
            _projectedBounds = Rect.Empty;
            _projectedCenter = default;
            return;
        }

        double minX = double.PositiveInfinity;
        double minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity;
        double maxY = double.NegativeInfinity;

        foreach (TileInstance instance in _drawOrder)
        {
            if (!IsInstanceVisible(instance))
                continue;

            foreach (Point point in GetProjectedPolygon(instance))
            {
                minX = Math.Min(minX, point.X);
                minY = Math.Min(minY, point.Y);
                maxX = Math.Max(maxX, point.X);
                maxY = Math.Max(maxY, point.Y);
            }
        }

        _projectedBounds = new Rect(new Point(minX, minY), new Point(maxX, maxY));
        _projectedCenter = new Point(
            (_projectedBounds.Left + _projectedBounds.Right) / 2,
            (_projectedBounds.Top + _projectedBounds.Bottom) / 2);
    }

    private void ApplyFit()
    {
        if (_projectedBounds.IsEmpty)
            return;

        double availableWidth = Math.Max(1, ActualWidth - 48);
        double availableHeight = Math.Max(1, ActualHeight - 48);
        double widthScale = availableWidth / Math.Max(1, _projectedBounds.Width);
        double heightScale = availableHeight / Math.Max(1, _projectedBounds.Height);
        _scale = Math.Clamp(Math.Min(widthScale, heightScale), 0.015, 30.0);
        _pan = default;
    }

    private Point GetMapPosition(MouseEventArgs e)
    {
        return ScreenToMap(e.GetPosition(this));
    }

    private Point ScreenToMap(Point point)
    {
        return point;
    }

    private Rect GetLogicalViewportBounds()
    {
        return new Rect(0, 0, ActualWidth, ActualHeight);
    }

    private TileInstance? HitTestInstance(Point position)
    {
        TileInstance? nearest = null;
        double nearestDistanceSquared = 64;

        foreach (TileInstance instance in _drawOrder
                     .Where(IsInstanceVisible)
                     .OrderByDescending(GetTileElevationBand)
                     .ThenByDescending(instance => IsSurfaceTile(instance) ? 0 : 1)
                     .ThenByDescending(GetTileRenderDepth))
        {
            if (_map is not null && _tileAssets is not null)
            {
                if (TryGetViewTileVisual(instance, out TileVisual? visual) && visual is not null)
                {
                    Rect imageBounds = GetScreenImageBounds(instance, visual);

                    if (imageBounds.Contains(position))
                    {
                        int pixelX = (int)((position.X - imageBounds.Left) / _scale);
                        int pixelY = (int)((position.Y - imageBounds.Top) / _scale);

                        if (visual.IsOpaque(pixelX, pixelY))
                            return instance;
                    }
                }
            }

            Point[] polygon = GetScreenPolygon(instance);

            if (ContainsPoint(polygon, position))
                return instance;

            Point center = new(
                (polygon[0].X + polygon[2].X) / 2,
                (polygon[0].Y + polygon[2].Y) / 2);
            Vector delta = position - center;
            double distanceSquared = delta.LengthSquared;

            if (distanceSquared < nearestDistanceSquared)
            {
                nearestDistanceSquared = distanceSquared;
                nearest = instance;
            }
        }

        return nearest;
    }

    private EntityInstance? HitTestEntity(Point position)
    {
        if (_entityFile is null)
            return null;

        foreach (EntityInstance entity in _entityFile.Entities
                     .Where(entity =>
                         entity.WorldY <= _visibleMaxY &&
                         IsEntityLayerVisible(entity) &&
                         !_vehicleOccupantIndices.Contains(entity.Index))
                     .OrderByDescending(entity => GetElevationBand(entity.WorldY))
                     .ThenByDescending(GetEntityRenderDepth))
        {
            if (HitTestEntity(entity, position))
                return entity;
        }

        return null;
    }

    private bool HitTestEntity(EntityInstance entity, Point position)
    {
        Point center = ToScreen(Project(entity.WorldX, entity.WorldY, entity.WorldZ));
        SpriteVisual? sprite = null;

        if (_spriteAssets is not null && !string.IsNullOrWhiteSpace(entity.SpritePath))
        {
            _spriteAssets.TryGet(
                entity.SpritePath,
                GetViewDirection(entity),
                GetSpriteSequenceIndex(entity),
                out sprite);
        }

        if (sprite is not null)
        {
            Rect bounds = GetEntityImageBounds(entity, sprite);

            if (bounds.Contains(position))
            {
                int pixelX = (int)((position.X - bounds.Left) / _scale);
                int pixelY = (int)((position.Y - bounds.Top) / _scale);

                if (sprite.IsOpaque(pixelX, pixelY))
                    return true;
            }
        }

        Vector delta = position - center;
        return delta.LengthSquared <= 100;
    }

    private void DrawEntity(
        DrawingContext drawingContext,
        EntityInstance entity,
        double pixelsPerDip)
    {
        if (entity.WorldY > _visibleMaxY || !IsEntityLayerVisible(entity))
            return;

        double radius = Math.Clamp(3.5 + _scale * 1.8, 4.0, 9.0);
        SpriteVisual? sprite = null;

        if (_spriteAssets is not null && !string.IsNullOrWhiteSpace(entity.SpritePath))
            _spriteAssets.TryGet(
                entity.SpritePath,
                GetViewDirection(entity),
                GetSpriteSequenceIndex(entity),
                out sprite);

        Point center = ToScreen(Project(entity.WorldX, entity.WorldY, entity.WorldZ));
        Rect spriteBounds = sprite is null ? Rect.Empty : GetEntityImageBounds(entity, sprite);

        if (sprite is not null)
        {
            if (!new Rect(RenderSize).IntersectsWith(spriteBounds))
                return;
        }
        else if (center.X < -12 || center.Y < -12 ||
                 center.X > ActualWidth + 12 || center.Y > ActualHeight + 12)
        {
            return;
        }

        Brush brush = GetEntityBrush(entity);

        if (sprite is not null && _scale >= 0.035)
        {
            drawingContext.DrawImage(sprite.Image, spriteBounds);
        }
        else if (entity.ClassName is "Actor" or "Vehicle")
        {
                double headRadius = radius * 0.38;
                Point head = new(center.X, center.Y - radius * 0.55);
                drawingContext.DrawEllipse(
                    brush,
                    EntityOutlinePen,
                    head,
                    headRadius,
                    headRadius);
                drawingContext.DrawRoundedRectangle(
                    brush,
                    EntityOutlinePen,
                    new Rect(
                        center.X - radius * 0.58,
                        center.Y - radius * 0.05,
                        radius * 1.16,
                        radius * 1.15),
                    radius * 0.32,
                    radius * 0.32);
        }
        else if (entity.ClassName is "SpawnPoint" or "WayPoint")
        {
                drawingContext.DrawRectangle(
                    brush,
                    EntityOutlinePen,
                    new Rect(center.X - radius, center.Y - radius, radius * 2, radius * 2));
        }
        else
        {
                drawingContext.DrawEllipse(brush, EntityOutlinePen, center, radius, radius);
        }

        if (_selectedEntities.Contains(entity))
            drawingContext.DrawEllipse(null, SelectedPen, center, radius + 3, radius + 3);

        string displayName = DisplayNameResolver?.Invoke(entity.DisplayName) ?? entity.DisplayName;

        if (entity == _selectedEntity && _scale >= 0.2 && !string.IsNullOrWhiteSpace(displayName))
        {
                var label = new FormattedText(
                    displayName,
                    CultureInfo.CurrentCulture,
                    FlowDirection.LeftToRight,
                    new Typeface("Segoe UI"),
                    11,
                    Brushes.White,
                    pixelsPerDip)
                {
                    MaxTextWidth = 150,
                    Trimming = TextTrimming.CharacterEllipsis
                };
            drawingContext.DrawText(label, new Point(center.X + radius + 3, center.Y - 7));
        }
    }

    private void DrawMapFields(
        DrawingContext drawingContext,
        Rect viewport,
        double pixelsPerDip)
    {
        if (!_showMapFields)
            return;

        var visibleExitCenters = new List<Point>();

        foreach (TileInstance tile in _exitTiles.Where(tile =>
                     tile.IsExit &&
                     IsInstanceVisible(tile) &&
                     IsTileOnScreen(tile, viewport)))
        {
            bool selected = _isExitFieldSelection && _selectedInstances.Contains(tile);
            int previewX = selected ? _tileDragAppliedX : 0;
            int previewZ = selected ? _tileDragAppliedZ : 0;
            Point[] polygon = previewX == 0 && previewZ == 0
                ? GetScreenPolygon(tile)
                : GetScreenPolygon(
                    tile.WorldX + previewX,
                    tile.WorldY,
                    tile.WorldZ + previewZ,
                    tile.SizeX,
                    tile.SizeY,
                    tile.SizeZ);
            DrawPolygon(
                drawingContext,
                polygon,
                selected ? SelectedBrush : ExitFieldBrush,
                selected ? SelectedPen : ExitFieldPen);
            visibleExitCenters.Add(new Point(
                polygon.Average(point => point.X),
                polygon.Average(point => point.Y)));
        }

        if (visibleExitCenters.Count > 0)
        {
            Point center = new(
                visibleExitCenters.Average(point => point.X),
                visibleExitCenters.Average(point => point.Y));
            DrawFieldLabel(drawingContext, "EXIT", center, ExitFieldPen.Brush, pixelsPerDip);
        }

        if (_entityFile is null)
            return;

        foreach (EntityInstance spawn in _entityFile.Entities.Where(entity =>
                     entity.ClassName == "SpawnPoint" &&
                     entity.WorldY <= _visibleMaxY))
        {
            Point center = ToScreen(Project(spawn.WorldX, spawn.WorldY, spawn.WorldZ));

            if (!viewport.Contains(center))
                continue;

            double radius = Math.Clamp(9 * _scale, 8, 22);
            drawingContext.DrawEllipse(EntryFieldBrush, EntryFieldPen, center, radius, radius);

            if (_selectedEntities.Contains(spawn))
                drawingContext.DrawEllipse(null, SelectedPen, center, radius + 4, radius + 4);
            drawingContext.DrawLine(
                EntryFieldPen,
                new Point(center.X - radius, center.Y),
                new Point(center.X + radius, center.Y));
            drawingContext.DrawLine(
                EntryFieldPen,
                new Point(center.X, center.Y - radius),
                new Point(center.X, center.Y + radius));
            DrawFieldLabel(
                drawingContext,
                "ENTRY",
                new Point(center.X, center.Y - radius - 13),
                EntryFieldPen.Brush,
                pixelsPerDip);
        }
    }

    private static void DrawFieldLabel(
        DrawingContext drawingContext,
        string text,
        Point center,
        Brush brush,
        double pixelsPerDip)
    {
        var label = new FormattedText(
            text,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface("Segoe UI Semibold"),
            11,
            brush,
            pixelsPerDip);
        drawingContext.DrawText(label, new Point(center.X - label.Width / 2, center.Y - label.Height / 2));
    }

    private bool IsTileOnScreen(TileInstance instance, Rect viewport)
    {
        Rect polygonBounds = GetBounds(GetScreenPolygon(instance));

        if (viewport.IntersectsWith(polygonBounds))
            return true;

        return _tileAssets is not null &&
            TryGetViewTileVisual(instance, out TileVisual? visual) &&
            visual is not null &&
            viewport.IntersectsWith(GetScreenImageBounds(instance, visual));
    }

    private bool IsEntityOnScreen(EntityInstance entity, Rect viewport)
    {
        if (_spriteAssets is not null &&
            _spriteAssets.TryGet(
                entity.SpritePath,
                GetViewDirection(entity),
                GetSpriteSequenceIndex(entity),
                out SpriteVisual? sprite) &&
            sprite is not null)
        {
            return viewport.IntersectsWith(GetEntityImageBounds(entity, sprite));
        }

        Point center = ToScreen(Project(entity.WorldX, entity.WorldY, entity.WorldZ));
        return center.X >= -12 && center.Y >= -12 &&
            center.X <= ActualWidth + 12 && center.Y <= ActualHeight + 12;
    }

    private void DrawTile(
        DrawingContext drawingContext,
        TileInstance instance,
        Rect viewport,
        bool drawDetails)
    {
        Point[] points = GetScreenPolygon(instance);
        Rect bounds = GetBounds(points);
        TileVisual? visual = null;

        if (_map is not null && _tileAssets is not null)
            TryGetViewTileVisual(instance, out visual);

        Rect imageBounds = visual is null ? Rect.Empty : GetScreenImageBounds(instance, visual);

        if (!viewport.IntersectsWith(bounds) &&
            (imageBounds.IsEmpty || !viewport.IntersectsWith(imageBounds)))
        {
            return;
        }

        if (visual is not null && _scale >= 0.035)
            drawingContext.DrawImage(visual.Image, imageBounds);

        if (_selectedInstances.Contains(instance))
        {
            DrawPolygon(drawingContext, points, SelectedBrush, SelectedPen);
        }
        else if (visual is not null)
        {
            return;
        }
        else if (!drawDetails || (bounds.Width < 3 && bounds.Height < 3))
        {
            Point center = new(
                (points[0].X + points[2].X) / 2,
                (points[0].Y + points[2].Y) / 2);
            drawingContext.DrawRectangle(
                TilePens[Math.Abs(instance.TileId) % TilePens.Length].Brush,
                null,
                new Rect(center.X - 0.75, center.Y - 0.75, 1.5, 1.5));
        }
        else
        {
            DrawPolygon(
                drawingContext,
                points,
                null,
                TilePens[Math.Abs(instance.TileId) % TilePens.Length]);
        }
    }

    private bool ShouldDrawEntityBeforeTile(EntityInstance entity, TileInstance tile)
    {
        int order = CompareRenderBoxes(GetEntityRenderBox(entity), GetTileRenderBox(tile));
        return order < 0 || order == 0 && GetEntityRenderDepth(entity) < GetTileRenderDepth(tile);
    }

    private bool IsEntityDrawnAboveTile(EntityInstance entity, TileInstance tile)
    {
        return !ShouldDrawEntityBeforeTile(entity, tile);
    }

    private double GetEntityRenderDepth(EntityInstance entity) => GetEntityRenderBox(entity).FallbackDepth;

    private double GetTileRenderDepth(TileInstance instance) => GetTileRenderBox(instance).FallbackDepth;

    private RenderBox GetEntityRenderBox(EntityInstance entity)
    {
        double width = 1;
        double height = 1;
        double depth = 1;

        if (_spriteAssets is not null &&
            _spriteAssets.TryGet(
                entity.SpritePath,
                GetViewDirection(entity),
                GetSpriteSequenceIndex(entity),
                out SpriteVisual? sprite) &&
            sprite is not null)
        {
            width = Math.Max(1, sprite.SizeX);
            height = Math.Max(1, sprite.SizeY);
            depth = Math.Max(1, sprite.SizeZ);
        }

        return GetRenderBox(
            entity.WorldX,
            entity.WorldY,
            entity.WorldZ,
            width,
            height,
            depth);
    }

    private RenderBox GetTileRenderBox(TileInstance instance) => GetRenderBox(
        instance.WorldX,
        instance.WorldY,
        instance.WorldZ,
        Math.Max(1, instance.SizeX),
        Math.Max(1, instance.SizeY),
        Math.Max(1, instance.SizeZ));

    private RenderBox GetRenderBox(
        double worldX,
        double worldY,
        double worldZ,
        double width,
        double height,
        double depth)
    {
        ViewFootprint footprint = GetViewFootprint(worldX, worldZ, width, depth);
        return new RenderBox(
            footprint.MinX,
            worldY,
            footprint.MinZ,
            footprint.MaxX,
            worldY + height,
            footprint.MaxZ);
    }

    private static int CompareRenderBoxes(RenderBox left, RenderBox right)
    {
        int vertical = left.MaxY <= right.MinY ? -1 : right.MaxY <= left.MinY ? 1 : 0;

        if (vertical != 0)
        {
            bool contradictsFootprint = vertical < 0
                ? right.MaxX <= left.MinX || right.MaxZ <= left.MinZ
                : left.MaxX <= right.MinX || left.MaxZ <= right.MinZ;
            return contradictsFootprint ? vertical : vertical * 2;
        }

        int horizontal = left.MaxX <= right.MinX ? -1 : right.MaxX <= left.MinX ? 1 : 0;

        if (horizontal != 0)
            return horizontal * 2;

        int depth = left.MaxZ <= right.MinZ ? -1 : right.MaxZ <= left.MinZ ? 1 : 0;
        return depth * 2;
    }

    private ViewFootprint GetEntityViewFootprint(EntityInstance entity)
    {
        if (_spriteAssets is not null &&
            _spriteAssets.TryGet(
                entity.SpritePath,
                GetViewDirection(entity),
                GetSpriteSequenceIndex(entity),
                out SpriteVisual? sprite) &&
            sprite is not null)
        {
            return GetViewFootprint(
                entity.WorldX,
                entity.WorldZ,
                sprite.SizeX,
                sprite.SizeZ);
        }

        return GetViewFootprint(entity.WorldX, entity.WorldZ, 1, 1);
    }

    private ViewFootprint GetTileViewFootprint(TileInstance instance) => GetViewFootprint(
        instance.WorldX,
        instance.WorldZ,
        instance.SizeX,
        instance.SizeZ);

    private void RefreshVehicleOccupants()
    {
        _vehicleOccupantIndices = [];

        if (_entityFile is null)
            return;

        EntityInstance[] vehicles = _entityFile.Entities
            .Where(entity => entity.ClassName == "Vehicle")
            .ToArray();
        HashSet<int> vehicleIndices = vehicles.Select(vehicle => vehicle.Index).ToHashSet();

        foreach (EntityInstance vehicle in vehicles)
        {
            foreach (EntityReference reference in vehicle.ObjectInfo.References.Where(reference =>
                         reference.TargetIndex > 0 && IsVehicleCrewReference(reference.Name)))
            {
                _vehicleOccupantIndices.Add(reference.TargetIndex);
            }
        }

        foreach (EntityInstance entity in _entityFile.Entities)
        {
            if (entity.ClassName != "Vehicle" &&
                entity.ObjectInfo.GetReferenceIndex("Vehicle") is int vehicleIndex &&
                vehicleIndices.Contains(vehicleIndex))
            {
                _vehicleOccupantIndices.Add(entity.Index);
            }
        }
    }

    private static bool IsVehicleCrewReference(string name)
    {
        return name.Equals("driver", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("gunner", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("seat", StringComparison.OrdinalIgnoreCase);
    }

    private bool IsSurfaceTile(TileInstance instance)
    {
        if (_map is null || instance.TileId < 0 || instance.TileId >= _map.TilePrototypes.Count)
            return false;

        return instance.SizeY <= 1 &&
            TileCategories.GetCategory(_map.TilePrototypes[instance.TileId].Path) == TileCategories.Floors;
    }

    private int GetTileElevationBand(TileInstance instance)
    {
        double supportHeight = instance.WorldY + (IsSurfaceTile(instance)
            ? Math.Max(1, instance.SizeY)
            : 1);
        return GetElevationBand(supportHeight);
    }

    private int GetElevationBand(double worldY)
    {
        // Fallout Tactics stores consecutive map storeys six world units apart.
        // Grouping by those bands prevents ground pieces and upper floors from being
        // depth-sorted through characters that live on a different storey.
        return (int)Math.Floor((worldY - MinimumWorldY) / StructuralGridStep);
    }

    private static int? GetSpriteSequenceIndex(EntityInstance entity) =>
        entity.ClassName is "Door" or "RotatingDoor"
            ? entity.ObjectInfo.GetInt32Property("sequenceIndex")
            : null;

    private void RefreshDrawOrder()
    {
        _drawOrder = _map?.TileInstances
            .OrderBy(
                instance => instance,
                Comparer<TileInstance>.Create(CompareTileRenderOrder))
            .ToArray() ?? [];
        _exitTiles = _drawOrder.Where(instance => instance.IsExit).ToArray();
        RefreshSurfaceGrid();
        InvalidateSceneOrder();
    }

    private void InvalidateSceneOrder()
    {
        unchecked
        {
            _sceneRevision++;
        }

        _sceneCacheKey = null;
        _cachedSceneOrder = [];
    }

    private void RefreshSurfaceGrid()
    {
        _surfaceGrid.Clear();
        TileInstance[] surfaces = _drawOrder.Where(IsSurfaceTile).ToArray();
        _surfaceHeights = surfaces.Select(tile => tile.WorldY).Distinct().Order().ToArray();
        _defaultSurfaceY = surfaces
            .GroupBy(tile => tile.WorldY)
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key)
            .Select(group => group.Key)
            .FirstOrDefault();

        foreach (TileInstance tile in surfaces)
        {
            var key = (tile.WorldY, FloorDivide(tile.WorldX, 12), FloorDivide(tile.WorldZ, 12));

            if (!_surfaceGrid.TryGetValue(key, out List<TileInstance>? bucket))
            {
                bucket = [];
                _surfaceGrid.Add(key, bucket);
            }

            bucket.Add(tile);
        }
    }

    private int CompareTileRenderOrder(TileInstance left, TileInstance right)
    {
        int order = CompareRenderBoxes(GetTileRenderBox(left), GetTileRenderBox(right));

        if (order != 0)
            return order;

        order = GetTileRenderDepth(left).CompareTo(GetTileRenderDepth(right));

        if (order != 0)
            return order;

        order = left.RegionIndex.CompareTo(right.RegionIndex);
        return order != 0 ? order : left.IndexInRegion.CompareTo(right.IndexInRegion);
    }

    private int CompareEntityRenderOrder(EntityInstance left, EntityInstance right)
    {
        int order = CompareRenderBoxes(GetEntityRenderBox(left), GetEntityRenderBox(right));

        if (order == 0)
            order = GetEntityRenderDepth(left).CompareTo(GetEntityRenderDepth(right));

        return order != 0 ? order : left.Index.CompareTo(right.Index);
    }

    private TilePrototype? FindRotatedPrototype(TileInstance instance, int steps)
    {
        if (_map is null)
            return null;

        return FindDirectionalPrototype(_map.TilePrototypes[instance.TileId], steps, true);
    }

    private TilePrototype GetViewPrototype(TileInstance instance)
    {
        if (_map is null)
            throw new InvalidOperationException("A map must be loaded before drawing its tiles.");

        TilePrototype prototype = _map.TilePrototypes[instance.TileId];
        return FindDirectionalPrototype(prototype, _viewQuarterTurns, false) ?? prototype;
    }

    private TilePrototype GetViewPrototype(TilePrototype prototype)
    {
        return FindDirectionalPrototype(prototype, _viewQuarterTurns, false) ?? prototype;
    }

    private bool TryGetViewTileVisual(TileInstance instance, out TileVisual? visual)
    {
        if (_map is null || _tileAssets is null)
        {
            visual = null;
            return false;
        }

        return TryGetViewTileVisual(_map.TilePrototypes[instance.TileId], out visual);
    }

    private bool TryGetViewTileVisual(TilePrototype prototype, out TileVisual? visual)
    {
        if (_tileAssets is null)
        {
            visual = null;
            return false;
        }

        TilePrototype viewPrototype = GetViewPrototype(prototype);

        if (!_tileAssets.TryGet(viewPrototype.Path, out visual) || visual is null)
            return _tileAssets.TryGet(prototype.Path, out visual);

        if (_viewQuarterTurns != 0 &&
            _tileAssets.TryGet(prototype.Path, out TileVisual? original) &&
            original is not null &&
            visual.MagentaRatio > original.MagentaRatio + 0.05)
        {
            visual = original;
        }

        return true;
    }

    private TilePrototype? FindDirectionalPrototype(
        TilePrototype prototype,
        int steps,
        bool tryFollowingDirections)
    {
        if (_map is null)
            return null;

        string currentPath = prototype.Path;
        Match match = DirectionTokenRegex.Match(currentPath);

        if (!match.Success)
            return null;

        string family = DirectionTokenRegex.Replace(currentPath, "{DIR}", 1);
        string currentDirection = match.Value.ToUpperInvariant();
        int currentIndex = Array.IndexOf(DirectionOrder, currentDirection);

        int attempts = tryFollowingDirections ? DirectionOrder.Length : 1;

        for (int offset = 1; offset <= attempts; offset++)
        {
            int directionIndex = ((currentIndex + steps * offset) % DirectionOrder.Length +
                DirectionOrder.Length) % DirectionOrder.Length;
            string wanted = family.Replace("{DIR}", DirectionOrder[directionIndex], StringComparison.Ordinal);
            TilePrototype? candidate = _map.TilePrototypes.FirstOrDefault(prototype =>
                prototype.Path.Equals(wanted, StringComparison.OrdinalIgnoreCase));

            if (candidate is not null)
                return candidate;
        }

        return null;
    }

    private bool IsEntityLayerVisible(EntityInstance entity)
    {
        return entity.ClassName switch
        {
            "Actor" or "Vehicle" => _showActors,
            "Light" or "SpawnPoint" or "WayPoint" => _showGuideEntities,
            _ => _showGameEntities
        };
    }

    private static Brush GetEntityBrush(EntityInstance entity)
    {
        return entity.ClassName switch
        {
            "Actor" or "Vehicle" => ActorBrush,
            "SpawnPoint" => SpawnBrush,
            "WayPoint" => WaypointBrush,
            _ => EntityBrush
        };
    }

    private void UpdatePlacementPreview(Point position)
    {
        if (!IsPlacing || _map is null || _scale <= 0)
        {
            _hasPlacementPreview = false;
            return;
        }

        TileInstance? surface = FindPlacementSurface(position);
        int worldY = surface?.WorldY ?? Math.Min(_visibleMaxY, _defaultSurfaceY);
        Point viewportCenter = new(ActualWidth / 2, ActualHeight / 2);
        double projectedX =
            (position.X - viewportCenter.X - _pan.X) / _scale + _projectedCenter.X;
        double projectedY =
            (position.Y - viewportCenter.Y - _pan.Y) / _scale + _projectedCenter.Y;
        double viewX = (projectedY + 7 * worldY) / 6.0 + projectedX / 12.0;
        double viewZ = (projectedY + 7 * worldY) / 6.0 - projectedX / 12.0;
        (double rawX, double rawZ) = ViewToWorld(viewX, viewZ);
        if (_placementPrototype is not null)
        {
            (int stepX, int stepZ) = GetSnapSteps(_placementPrototype);
            TileInstance? gridOrigin = _map.TileInstances.FirstOrDefault(
                instance => instance.TileId == _placementPrototype.Id);

            _placementWorldX = SnapCoordinate(rawX, stepX, gridOrigin?.WorldX ?? 0);
            _placementWorldY = worldY;
            _placementWorldZ = SnapCoordinate(rawZ, stepZ, gridOrigin?.WorldZ ?? 0);
            _placementRegionIndex = surface?.RegionIndex ?? gridOrigin?.RegionIndex;
        }
        else
        {
            _placementEntityWorldX = (float)Math.Round(rawX);
            _placementEntityWorldY = worldY;
            _placementEntityWorldZ = (float)Math.Round(rawZ);
        }

        _hasPlacementPreview = true;
        InvalidateVisual();
    }

    private TileInstance? FindPlacementSurface(Point position)
    {
        foreach (RenderHit hit in _renderHitOrder.AsEnumerable().Reverse())
        {
            if (hit.Tile is TileInstance tile &&
                IsSurfaceTile(tile) &&
                tile.WorldY <= _visibleMaxY &&
                ContainsPoint(GetScreenPolygon(tile), position))
            {
                return tile;
            }
        }

        TileInstance? nearest = null;
        double nearestDistanceSquared = double.MaxValue;

        foreach (int height in _surfaceHeights.Where(height => height <= _visibleMaxY))
        {
            (double rawX, double rawZ) = ScreenPointToWorld(position, height);
            int gridX = FloorDivide((int)Math.Floor(rawX), 12);
            int gridZ = FloorDivide((int)Math.Floor(rawZ), 12);

            for (int offsetZ = -2; offsetZ <= 2; offsetZ++)
            {
                for (int offsetX = -2; offsetX <= 2; offsetX++)
                {
                    if (!_surfaceGrid.TryGetValue(
                            (height, gridX + offsetX, gridZ + offsetZ),
                            out List<TileInstance>? candidates))
                    {
                        continue;
                    }

                    foreach (TileInstance candidate in candidates)
                    {
                        Rect bounds = GetBounds(GetScreenPolygon(candidate));
                        double distanceSquared = DistanceSquaredToRect(position, bounds);

                        if (distanceSquared < nearestDistanceSquared)
                        {
                            nearestDistanceSquared = distanceSquared;
                            nearest = candidate;
                        }
                    }
                }
            }
        }

        double maximumDistance = Math.Max(48, 96 * _scale);
        return nearestDistanceSquared <= maximumDistance * maximumDistance ? nearest : null;
    }

    private (double X, double Z) ScreenPointToWorld(Point position, double worldY)
    {
        Point viewportCenter = new(ActualWidth / 2, ActualHeight / 2);
        double projectedX =
            (position.X - viewportCenter.X - _pan.X) / _scale + _projectedCenter.X;
        double projectedY =
            (position.Y - viewportCenter.Y - _pan.Y) / _scale + _projectedCenter.Y;
        double viewX = (projectedY + 7 * worldY) / 6.0 + projectedX / 12.0;
        double viewZ = (projectedY + 7 * worldY) / 6.0 - projectedX / 12.0;
        return ViewToWorld(viewX, viewZ);
    }

    private static double DistanceSquaredToRect(Point point, Rect rect)
    {
        double deltaX = point.X < rect.Left
            ? rect.Left - point.X
            : point.X > rect.Right
                ? point.X - rect.Right
                : 0;
        double deltaY = point.Y < rect.Top
            ? rect.Top - point.Y
            : point.Y > rect.Bottom
                ? point.Y - rect.Bottom
                : 0;
        return deltaX * deltaX + deltaY * deltaY;
    }

    private static int FloorDivide(int value, int divisor) =>
        (int)Math.Floor((double)value / divisor);

    private bool RequestCurrentPlacement()
    {
        if (!_hasPlacementPreview)
            return false;

        if (_placementPrototype is not null)
        {
            PlacementRequested?.Invoke(
                this,
                new TilePlacementRequestedEventArgs(
                    _placementPrototype,
                    _placementWorldX,
                    _placementWorldY,
                    _placementWorldZ,
                    _placementRegionIndex));
            return true;
        }

        if (_placementEntitySource is not null)
        {
            EntityPlacementRequested?.Invoke(
                this,
                new EntityPlacementRequestedEventArgs(
                    _placementEntitySource,
                    _placementEntityWorldX,
                    _placementEntityWorldY,
                    _placementEntityWorldZ));
            return true;
        }

        return false;
    }

    private void DrawPlacementPreview(DrawingContext drawingContext)
    {
        if (!_hasPlacementPreview)
            return;

        if (_placementEntitySource is not null)
        {
            Point center = ToScreen(Project(
                _placementEntityWorldX,
                _placementEntityWorldY,
                _placementEntityWorldZ));
            SpriteVisual? sprite = null;

            if (_spriteAssets is not null)
            {
                _spriteAssets.TryGet(
                    _placementEntitySource.SpritePath,
                    GetViewDirection(_placementEntitySource),
                    GetSpriteSequenceIndex(_placementEntitySource),
                    out sprite);
            }

            drawingContext.PushOpacity(0.7);

            if (sprite is not null)
            {
                drawingContext.DrawImage(
                    sprite.Image,
                    GetEntityImageBounds(
                        _placementEntityWorldX,
                        _placementEntityWorldY,
                        _placementEntityWorldZ,
                        sprite));
            }
            else
            {
                drawingContext.DrawEllipse(ActorBrush, EntityOutlinePen, center, 9, 9);
            }

            drawingContext.Pop();
            drawingContext.DrawEllipse(null, SelectedPen, center, 12, 12);
            return;
        }

        if (_placementPrototype is null)
            return;

        Point[] points = GetScreenPolygon(
            _placementWorldX,
            _placementWorldY,
            _placementWorldZ,
            _placementPrototype.SizeX,
            _placementPrototype.SizeY,
            _placementPrototype.SizeZ);

        if (_tileAssets is not null &&
            TryGetViewTileVisual(_placementPrototype, out TileVisual? visual) &&
            visual is not null)
        {
            Rect bounds = GetScreenImageBounds(
                _placementWorldX,
                _placementWorldY,
                _placementWorldZ,
                _placementPrototype.SizeX,
                _placementPrototype.SizeZ,
                visual);
            drawingContext.PushOpacity(0.62);
            drawingContext.DrawImage(visual.Image, bounds);
            drawingContext.Pop();
        }

        DrawPolygon(drawingContext, points, SelectedBrush, SelectedPen);
    }

    private (int X, int Z) GetSnapSteps(int tileId)
    {
        if (_map is null || tileId < 0 || tileId >= _map.TilePrototypes.Count)
            return (1, 1);

        return GetSnapSteps(_map.TilePrototypes[tileId]);
    }

    private static (int X, int Z) GetSnapSteps(TilePrototype prototype)
    {
        if (!TileCategories.UsesStructuralGrid(prototype.Path))
            return (1, 1);

        return (StructuralGridStep, StructuralGridStep);
    }

    private static int SnapDelta(double value, int step)
    {
        return checked((int)Math.Round(value / step) * step);
    }

    private static int SnapCoordinate(double value, int step, int origin)
    {
        return checked(origin + (int)Math.Round((value - origin) / step) * step);
    }

    private bool IsInstanceVisible(TileInstance instance) => instance.WorldY <= _visibleMaxY;

    private int GetRecommendedMaximumHeight()
    {
        if (_map is null || _drawOrder.Length == 0)
            return MaximumWorldY;

        int highest = MaximumWorldY;
        TileInstance[] highestLayer = _drawOrder
            .Where(instance => instance.WorldY == highest)
            .ToArray();
        bool isBlackCoverLayer = highestLayer.Length > 0 && highestLayer.All(instance =>
            _map.TilePrototypes[instance.TileId].Path.Contains(
                "BLACK",
                StringComparison.OrdinalIgnoreCase));

        if (!isBlackCoverLayer)
            return highest;

        return _drawOrder
            .Where(instance => instance.WorldY < highest)
            .Select(instance => instance.WorldY)
            .DefaultIfEmpty(highest)
            .Max();
    }

    private Point[] GetScreenPolygon(TileInstance instance)
    {
        Point[] points = GetProjectedPolygon(instance);

        return ToScreen(points);
    }

    private Point[] GetScreenPolygon(
        int worldX,
        int worldY,
        int worldZ,
        int sizeX,
        int sizeY,
        int sizeZ)
    {
        Point[] points = GetProjectedPolygon(worldX, worldY, worldZ, sizeX, sizeY, sizeZ);
        return ToScreen(points);
    }

    private Point[] ToScreen(Point[] points)
    {

        for (int index = 0; index < points.Length; index++)
        {
            points[index] = new Point(
                (points[index].X - _projectedCenter.X) * _scale + ActualWidth / 2 + _pan.X,
                (points[index].Y - _projectedCenter.Y) * _scale + ActualHeight / 2 + _pan.Y);
        }

        return points;
    }

    private Point ToScreen(Point point)
    {
        return new Point(
            (point.X - _projectedCenter.X) * _scale + ActualWidth / 2 + _pan.X,
            (point.Y - _projectedCenter.Y) * _scale + ActualHeight / 2 + _pan.Y);
    }

    private Rect GetScreenImageBounds(TileInstance instance, TileVisual visual)
    {
        return GetScreenImageBounds(
            instance.WorldX,
            instance.WorldY,
            instance.WorldZ,
            instance.SizeX,
            instance.SizeZ,
            visual);
    }

    private Rect GetScreenImageBounds(
        int worldX,
        int worldY,
        int worldZ,
        int width,
        int depth,
        TileVisual visual)
    {
        (double viewX, double viewZ) = GetViewFootprintOrigin(
            worldX,
            worldZ,
            width,
            depth);
        Point origin = ProjectView(viewX, worldY, viewZ);
        double left =
            (origin.X + visual.OffsetX - _projectedCenter.X) * _scale +
            ActualWidth / 2 + _pan.X;
        double top =
            (origin.Y + visual.OffsetY - _projectedCenter.Y) * _scale +
            ActualHeight / 2 + _pan.Y;

        return new Rect(
            left,
            top,
            Math.Max(0.5, visual.Image.PixelWidth * _scale),
            Math.Max(0.5, visual.Image.PixelHeight * _scale));
    }

    private Rect GetEntityImageBounds(EntityInstance entity, SpriteVisual visual)
    {
        return GetEntityImageBounds(
            entity.WorldX,
            entity.WorldY,
            entity.WorldZ,
            visual);
    }

    private Rect GetEntityImageBounds(
        float worldX,
        float worldY,
        float worldZ,
        SpriteVisual visual)
    {
        Point origin = Project(worldX, worldY, worldZ);
        double left =
            (origin.X + visual.OffsetX - _projectedCenter.X) * _scale +
            ActualWidth / 2 + _pan.X;
        double top =
            (origin.Y + visual.OffsetY - _projectedCenter.Y) * _scale +
            ActualHeight / 2 + _pan.Y;

        return new Rect(
            left,
            top,
            Math.Max(0.5, visual.Image.PixelWidth * _scale),
            Math.Max(0.5, visual.Image.PixelHeight * _scale));
    }

    private Point[] GetProjectedPolygon(TileInstance instance)
    {
        return GetProjectedPolygon(
            instance.WorldX,
            instance.WorldY,
            instance.WorldZ,
            instance.SizeX,
            instance.SizeY,
            instance.SizeZ);
    }

    private Point[] GetProjectedPolygon(
        int worldX,
        int worldY,
        int worldZ,
        int width,
        int height,
        int depth)
    {
        double x = worldX;
        double y = worldY + height;
        double z = worldZ;
        double sizeX = Math.Max(1, width);
        double sizeZ = Math.Max(1, depth);

        return
        [
            Project(x, y, z),
            Project(x + sizeX, y, z),
            Project(x + sizeX, y, z + sizeZ),
            Project(x, y, z + sizeZ)
        ];
    }

    private Point Project(double x, double y, double z)
    {
        (double viewX, double viewZ) = WorldToView(x, z);
        return ProjectView(viewX, y, viewZ);
    }

    private static Point ProjectView(double x, double y, double z)
    {
        return new Point(6 * (x - z), 3 * (x + z) - 7 * y);
    }

    private (double X, double Z) WorldToView(double x, double z)
    {
        return _viewQuarterTurns switch
        {
            1 => (-z, x),
            2 => (-x, -z),
            3 => (z, -x),
            _ => (x, z)
        };
    }

    private (double X, double Z) ViewToWorld(double x, double z)
    {
        return _viewQuarterTurns switch
        {
            1 => (z, -x),
            2 => (-x, -z),
            3 => (-z, x),
            _ => (x, z)
        };
    }

    private (double X, double Z) ProjectedDeltaToWorld(double projectedX, double projectedY)
    {
        double viewX = projectedY / 6.0 + projectedX / 12.0;
        double viewZ = projectedY / 6.0 - projectedX / 12.0;
        return ViewToWorld(viewX, viewZ);
    }

    private (double X, double Y, double Z) GetWorldPointAtViewportCenter()
    {
        if (_scale <= 0 || _projectedBounds.IsEmpty)
            return default;

        double worldY = Math.Min(_visibleMaxY, RecommendedMaxWorldY);
        double projectedX = _projectedCenter.X - _pan.X / _scale;
        double projectedY = _projectedCenter.Y - _pan.Y / _scale;
        double viewX = (projectedY + 7 * worldY) / 6.0 + projectedX / 12.0;
        double viewZ = (projectedY + 7 * worldY) / 6.0 - projectedX / 12.0;
        (double worldX, double worldZ) = ViewToWorld(viewX, viewZ);
        return (worldX, worldY, worldZ);
    }

    private (double X, double Z) GetViewFootprintOrigin(
        double worldX,
        double worldZ,
        double width,
        double depth)
    {
        (double X, double Z)[] corners =
        [
            WorldToView(worldX, worldZ),
            WorldToView(worldX + Math.Max(1, width), worldZ),
            WorldToView(worldX + Math.Max(1, width), worldZ + Math.Max(1, depth)),
            WorldToView(worldX, worldZ + Math.Max(1, depth))
        ];
        return (corners.Min(point => point.X), corners.Min(point => point.Z));
    }

    private ViewFootprint GetViewFootprint(
        double worldX,
        double worldZ,
        double width,
        double depth)
    {
        (double X, double Z)[] corners =
        [
            WorldToView(worldX, worldZ),
            WorldToView(worldX + Math.Max(1, width), worldZ),
            WorldToView(worldX + Math.Max(1, width), worldZ + Math.Max(1, depth)),
            WorldToView(worldX, worldZ + Math.Max(1, depth))
        ];
        return new ViewFootprint(
            corners.Min(point => point.X),
            corners.Min(point => point.Z),
            corners.Max(point => point.X),
            corners.Max(point => point.Z));
    }

    private double GetViewDepth(double worldX, double worldZ)
    {
        (double viewX, double viewZ) = WorldToView(worldX, worldZ);
        return viewX + viewZ;
    }

    private double GetTileViewDepth(TileInstance instance)
    {
        (double viewX, double viewZ) = GetViewFootprintOrigin(
            instance.WorldX,
            instance.WorldZ,
            instance.SizeX,
            instance.SizeZ);
        return viewX + viewZ;
    }

    private int GetViewDirection(EntityInstance entity)
    {
        return ((entity.Direction + _viewQuarterTurns * 2) % 8 + 8) % 8;
    }

    private static Rect GetBounds(Point[] points)
    {
        double minX = points.Min(point => point.X);
        double minY = points.Min(point => point.Y);
        double maxX = points.Max(point => point.X);
        double maxY = points.Max(point => point.Y);
        return new Rect(new Point(minX, minY), new Point(maxX, maxY));
    }

    private static bool ContainsPoint(Point[] polygon, Point point)
    {
        bool? sign = null;

        for (int index = 0; index < polygon.Length; index++)
        {
            Point start = polygon[index];
            Point end = polygon[(index + 1) % polygon.Length];
            double cross = (end.X - start.X) * (point.Y - start.Y) -
                           (end.Y - start.Y) * (point.X - start.X);

            if (Math.Abs(cross) < 0.001)
                continue;

            bool currentSign = cross > 0;

            if (sign is null)
                sign = currentSign;
            else if (sign != currentSign)
                return false;
        }

        return sign is not null;
    }

    private static void DrawPolygon(
        DrawingContext drawingContext,
        Point[] points,
        Brush? fill,
        Pen pen)
    {
        var geometry = new StreamGeometry();

        using (StreamGeometryContext context = geometry.Open())
        {
            context.BeginFigure(points[0], fill is not null, true);
            context.PolyLineTo(points.AsSpan(1).ToArray(), true, false);
        }

        geometry.Freeze();
        drawingContext.DrawGeometry(fill, pen, geometry);
    }

    private static Brush CreateBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Pen CreatePen(Color color, double thickness)
    {
        var pen = new Pen(CreateBrush(color), thickness);
        pen.Freeze();
        return pen;
    }

    private static Pen[] CreateTilePens()
    {
        Color[] colors =
        [
            Color.FromRgb(92, 129, 87),
            Color.FromRgb(108, 124, 140),
            Color.FromRgb(139, 112, 84),
            Color.FromRgb(103, 139, 137),
            Color.FromRgb(137, 104, 123),
            Color.FromRgb(136, 133, 91)
        ];

        return colors.Select(color => CreatePen(color, 0.8)).ToArray();
    }

    private readonly record struct ViewFootprint(
        double MinX,
        double MinZ,
        double MaxX,
        double MaxZ)
    {
        public double Depth => (MinX + MaxX + MinZ + MaxZ) / 2;

        public bool IsStrictlyBehind(ViewFootprint other) =>
            MaxX <= other.MinX || MaxZ <= other.MinZ;
    }

    private readonly record struct RenderBox(
        double MinX,
        double MinY,
        double MinZ,
        double MaxX,
        double MaxY,
        double MaxZ)
    {
        public double FallbackDepth =>
            (MinX + MaxX + MinZ + MaxZ) / 2 + (MinY + MaxY) / 14;
    }

    private sealed record SceneElement(
        TileInstance? Tile,
        EntityInstance? Entity,
        RenderBox Box,
        Rect ScreenBounds,
        int StableIndex)
    {
        public double FallbackDepth => Box.FallbackDepth;
    }

    private readonly record struct RenderEdge(int Before, int After, bool IsWeak);

    private readonly record struct SceneCacheKey(
        int Revision,
        int ViewQuarterTurns,
        int VisibleMaximumY,
        double Scale,
        double PanX,
        double PanY,
        double Width,
        double Height,
        int TileCount,
        int EntityCount);

    private readonly record struct RenderHit(TileInstance? Tile, EntityInstance? Entity);
}
