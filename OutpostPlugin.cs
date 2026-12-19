namespace OutpostHelper;

using System.Numerics;
using System.Text.Json;
using GameHelper;
using GameHelper.Plugin;
using GameHelper.RemoteObjects.States.InGameStateObjects;
using GameHelper.RemoteObjects.UiElement;
using ImGuiNET;
using GridPosition = (int X, int Y);

public sealed class OutpostSettings : IPSettings
{
    public HashSet<string> Selected { get; set; } = new(RecruitCatalog.Maraketh.Units, StringComparer.OrdinalIgnoreCase);
    public NeutralRole NeutralRole { get; set; }
    public NeutralSort NeutralSort { get; set; }
    public RecruitRank NeutralRank { get; set; } = RecruitRank.Elite;
}

public sealed class OutpostPlugin : PCore<OutpostSettings>
{
    internal const string OutpostMapId = "Conquerors_Endgame_Recruit";
    // Two bytes on a recruitment node: reserved byte, then ConquerorsAtlasRecruits row index.
    private const int RecruitRowOffset = 0x366;
    private const int MaxRouteMaps = 20;
    private const int DestinationOnlyMaps = 4;
    private readonly Dictionary<GridPosition, NodeGeometry> frameNodes = [];
    private readonly HashSet<(GridPosition From, GridPosition To)> drawnEdges = [];
    private readonly List<RouteSegment> frameSegments = [];
    private readonly List<(Vector2 Point, Vector2 Direction, Recruit Recruit, int Maps)> continuations = [];
    private readonly List<AtlasLabel> destinationLabels = [];
    private readonly List<LabelBounds> occupiedLabels = [];
    private readonly Dictionary<GridPosition, SortedSet<string>> startLabels = [];
    private readonly List<GridPosition> projectionAnchors = [];
    private AtlasProjection? frameProjection;
    private bool projectionChecked;
    private nint atlasAddress;
    private int atlasChildCount;
    private AtlasRoutes routes = new([]);
    private List<(AtlasMapNode Node, Recruit Recruit)> outposts = [];
    private long refreshAt;
    private string SettingsPath => Path.Combine(this.DllDirectory, "config", "settings.json");

    private readonly record struct NodeGeometry(Vector2 Center, bool Visible);
    private readonly record struct RouteSegment(Vector2 Start, Vector2 End);
    private readonly record struct AtlasLabel(Vector2 Center, Recruit Recruit, int? Maps, bool ShowRing = true);
    private readonly record struct LabelBounds(Vector2 Min, Vector2 Max)
    {
        public bool Overlaps(LabelBounds other) =>
            this.Min.X < other.Max.X && this.Max.X > other.Min.X &&
            this.Min.Y < other.Max.Y && this.Max.Y > other.Min.Y;
    }

    public override string GetDescription() => "Find recruitment outposts and draw the shortest route from an accessible map.";

    public override void OnEnable(bool isGameOpened)
    {
        var settingsPath = this.SettingsPath;
        if (!File.Exists(settingsPath))
            settingsPath = Path.Combine(Path.GetDirectoryName(this.DllDirectory)!, "MarakethOutposts", "config", "settings.json");
        if (!File.Exists(settingsPath)) return;
        try { this.Settings = JsonSerializer.Deserialize<OutpostSettings>(File.ReadAllText(settingsPath)) ?? new(); }
        catch (JsonException) { this.Settings = new(); }
        this.Settings.Selected = new(this.Settings.Selected ?? [], StringComparer.OrdinalIgnoreCase);
    }

    public override void OnDisable()
    {
        this.atlasAddress = 0;
        this.refreshAt = 0;
    }

    public override void SaveSettings()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(this.SettingsPath)!);
        File.WriteAllText(this.SettingsPath, JsonSerializer.Serialize(this.Settings));
    }

    public override void DrawSettings()
    {
        foreach (var faction in RecruitCatalog.Factions)
        {
            var count = faction.Units.Count(this.Settings.Selected.Contains);
            if (!ImGui.CollapsingHeader($"{faction.Name} ({count}/{faction.Units.Length})###{faction.Name}")) continue;
            ImGui.PushID(faction.Name);
            if (ImGui.SmallButton("Select all")) this.Settings.Selected.UnionWith(faction.Units);
            ImGui.SameLine();
            if (ImGui.SmallButton("Clear selection")) this.Settings.Selected.ExceptWith(faction.Units);
            foreach (var unit in faction.Units)
                this.DrawRecruitCheckbox(unit, Recruit.ShortName(unit));
            ImGui.PopID();
        }

        this.DrawNeutralSettings();
        ImGui.TextDisabled($"Recruitment outposts: {this.outposts.Count}");
    }

    private void DrawNeutralSettings()
    {
        var count = RecruitCatalog.Neutral.Count(unit => this.Settings.Selected.Contains(unit.Name));
        if (!ImGui.CollapsingHeader($"Neutral ({count}/{RecruitCatalog.Neutral.Length})###Neutral")) return;

        ImGui.PushID("Neutral");
        var role = (int)this.Settings.NeutralRole;
        var sort = (int)this.Settings.NeutralSort;
        var rank = (int)this.Settings.NeutralRank;
        ImGui.SetNextItemWidth(110f);
        if (ImGui.Combo("Type", ref role, "All\0Melee\0Ranged\0"))
            this.Settings.NeutralRole = (NeutralRole)role;
        ImGui.SetNextItemWidth(110f);
        if (ImGui.Combo("Sort", ref sort, "Name\0Best value\0"))
            this.Settings.NeutralSort = (NeutralSort)sort;
        ImGui.SetNextItemWidth(110f);
        if (ImGui.Combo("Compare rank", ref rank, "Regular\0Veteran\0Elite\0"))
            this.Settings.NeutralRank = (RecruitRank)rank;

        var units = RecruitCatalog.GetNeutral(this.Settings.NeutralRole, this.Settings.NeutralSort, this.Settings.NeutralRank);
        var visibleNames = units.Select(unit => unit.Name);
        if (ImGui.SmallButton("Select shown")) this.Settings.Selected.UnionWith(visibleNames);
        ImGui.SameLine();
        if (ImGui.SmallButton("Clear selection"))
            this.Settings.Selected.ExceptWith(RecruitCatalog.Neutral.Select(unit => unit.Name));
        ImGui.TextDisabled("Selections apply to all three ranks.");

        foreach (var unit in units)
        {
            this.DrawRecruitCheckbox(unit.Name, unit.Name);
            var power = unit.PowerAtRank(this.Settings.NeutralRank);
            var value = unit.PowerPerThousandGold(this.Settings.NeutralRank);
            var stats = $"{power:0.#} Power · {unit.Gold}g · {value:0.#}/1k";
            var right = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;
            if (ImGui.GetItemRectMax().X + ImGui.GetStyle().ItemSpacing.X + ImGui.CalcTextSize(stats).X <= right)
                ImGui.SameLine();
            ImGui.TextDisabled(stats);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Army Power, Gold, and Power per 1,000 Gold at the selected rank.");
        }

        ImGui.PopID();
    }

    private void DrawRecruitCheckbox(string name, string displayName)
    {
        var selected = this.Settings.Selected.Contains(name);
        if (ImGui.Checkbox($"{displayName}###{name}", ref selected))
        {
            if (selected) this.Settings.Selected.Add(name);
            else this.Settings.Selected.Remove(name);
        }

        if (name != displayName && ImGui.IsItemHovered()) ImGui.SetTooltip(name);
    }

    public override void DrawUI()
    {
        var ui = Core.States.InGameStateObject.GameUi;
        var atlas = ui.Atlas;
        if (!Core.Process.Foreground || atlas.Address == 0 || !atlas.IsVisible)
        {
            this.atlasAddress = 0;
            this.projectionAnchors.Clear();
            return;
        }

        var display = ImGui.GetIO().DisplaySize;
        var min = Vector2.Max(atlas.Position, Vector2.Zero);
        var max = Vector2.Min(atlas.Position + atlas.Size, display);
        if (min.X >= max.X || min.Y >= max.Y) return;

        var totalChildren = atlas.TotalChildrens;
        var now = Environment.TickCount64;
        if (this.atlasAddress != atlas.Address || this.atlasChildCount != totalChildren || now >= this.refreshAt)
        {
            this.Refresh(ui.AtlasMaps, ui.AtlasOceanButtons, node => TryReadGeometry(atlas, totalChildren, node, out var geometry) &&
                geometry.Visible && InBounds(geometry.Center, min + new Vector2(48, 85), max - new Vector2(48, 135)));
            this.atlasAddress = atlas.Address;
            this.atlasChildCount = totalChildren;
            this.refreshAt = now + 350;
        }

        var draw = ImGui.GetBackgroundDrawList();
        var color = ImGui.GetColorU32(new Vector4(1f, 0.74f, 0.29f, 1f));
        var shadow = ImGui.GetColorU32(new Vector4(0.06f, 0.04f, 0.03f, 0.92f));
        this.frameNodes.Clear();
        this.frameProjection = null;
        this.projectionChecked = false;
        this.drawnEdges.Clear();
        this.frameSegments.Clear();
        this.continuations.Clear();
        this.startLabels.Clear();
        this.destinationLabels.Clear();
        this.occupiedLabels.Clear();

        draw.PushClipRect(min, max, true);
        try
        {
            foreach (var (node, recruit) in this.outposts)
            {
                if (!this.Settings.Selected.Contains(recruit.Name)) continue;
                var target = AtlasRoutes.Key(node);
                if (!this.routes.TryGetStart(target, out var source, out var maps) || maps is < 1 or > MaxRouteMaps) continue;
                this.CollectRoute(atlas, totalChildren, source, target, recruit, maps, min, max);
                if (!this.startLabels.TryGetValue(source, out var labels))
                    this.startLabels[source] = labels = new(StringComparer.Ordinal);
                if (maps > DestinationOnlyMaps) labels.Add(RouteLabel(recruit.Label, maps));
            }

            foreach (var segment in this.frameSegments)
                draw.AddLine(segment.Start, segment.End, shadow, 5f);
            foreach (var segment in this.frameSegments)
                draw.AddLine(segment.Start, segment.End, color, 2.4f);

            foreach (var (node, recruit) in this.outposts)
            {
                if (!this.Settings.Selected.Contains(recruit.Name)) continue;
                if (!this.TryGetGeometry(atlas, totalChildren, AtlasRoutes.Key(node), out var geometry) ||
                    !geometry.Visible || !InBounds(geometry.Center, min, max)) continue;
                var maps = this.routes.TryGetStart(AtlasRoutes.Key(node), out _, out var count) ? (int?)count : null;
                this.destinationLabels.Add(new(geometry.Center, recruit, maps));
            }

            var mouse = ImGui.GetMousePos();
            var canHover = !ImGui.IsWindowHovered(ImGuiHoveredFlags.AnyWindow);
            string? hoverText = null;
            var hoverDistance = 18f * 18f;
            foreach (var (source, labels) in this.startLabels)
            {
                if (!this.TryGetGeometry(atlas, totalChildren, source, out var geometry) ||
                    !geometry.Visible || !InBounds(geometry.Center, min, max)) continue;
                var dot = geometry.Center;
                draw.AddCircleFilled(dot, 5f, shadow, 12);
                draw.AddCircleFilled(dot, 3.5f, color, 12);
                this.ReserveMarker(geometry.Center);
                var distance = Vector2.DistanceSquared(dot, mouse);
                if (canHover && labels.Count > 0 && distance <= 8f * 8f && distance < hoverDistance)
                {
                    hoverDistance = distance;
                    hoverText = string.Join("\n", labels);
                }
            }

            foreach (var (point, direction, recruit, maps) in this.continuations)
            {
                if (direction != Vector2.Zero)
                {
                    var normal = new Vector2(-direction.Y, direction.X);
                    var basePoint = point - direction * 13f;
                    draw.AddTriangleFilled(point, basePoint + normal * 6f, basePoint - normal * 6f, color);
                    if (maps <= DestinationOnlyMaps) continue;
                }

                this.destinationLabels.Add(new(point, recruit, maps, ShowRing: direction == Vector2.Zero));
            }

            foreach (var marker in this.destinationLabels)
                this.ReserveMarker(marker.Center);

            foreach (var marker in this.destinationLabels.OrderBy(marker => marker.Maps ?? int.MaxValue))
            {
                if (marker.ShowRing) draw.AddCircle(marker.Center, 16f, color, 24, 2f);

                var distance = Vector2.DistanceSquared(marker.Center, mouse);
                if (canHover && distance < hoverDistance)
                {
                    hoverDistance = distance;
                    hoverText = RouteLabel(marker.Recruit.Label, marker.Maps);
                }

                this.TryDrawLabel(draw, marker.Center, RouteLabel(marker.Recruit.ShortLabel, marker.Maps), min, max, color, shadow);
            }

            if (hoverText is not null) ImGui.SetTooltip(hoverText);
        }
        finally { draw.PopClipRect(); }
    }

    private void Refresh(IReadOnlyList<AtlasMapNode> snapshot, IReadOnlyList<AtlasRegionButton> ships,
        Func<AtlasMapNode, bool> isVisibleStart)
    {
        var uncharted = ships.Select(ship => AtlasRoutes.Chunk((ship.GridPosition.X, ship.GridPosition.Y))).ToHashSet();
        this.routes = new(snapshot, uncharted, isVisibleStart);
        this.outposts = [];
        foreach (var node in this.routes.Nodes.Values)
        {
            // On recruitment nodes, completion means the available troops have been collected.
            if (node.MapId != OutpostMapId || node.State == AtlasMapNodeState.CompletedBase) continue;
            if (ReadRecruit(node) is { } recruit) this.outposts.Add((node, recruit));
        }
    }

    private static Recruit? ReadRecruit(AtlasMapNode node)
    {
        var knownRow = Core.Process.TryRead<ushort>(node.Address + RecruitRowOffset, out var field) &&
            (field & 0xFF) == 0 && (field >> 8) < RecruitCatalog.RowCount;
        return knownRow ? RecruitCatalog.Get((byte)(field >> 8)) : null;
    }

    private bool TryGetGeometry(UiElementBase atlas, int totalChildren, GridPosition grid, out NodeGeometry geometry)
    {
        if (this.frameNodes.TryGetValue(grid, out geometry)) return true;
        if (!this.routes.Nodes.TryGetValue(grid, out var node) ||
            !TryReadGeometry(atlas, totalChildren, node, out geometry)) return false;
        this.frameNodes.Add(grid, geometry);
        return true;
    }

    private static bool TryReadGeometry(UiElementBase atlas, int totalChildren, AtlasMapNode node, out NodeGeometry geometry)
    {
        geometry = default;
        if (node.Index < 0 || node.Index >= totalChildren ||
            atlas[node.Index] is not { } element || element.Address != node.Address) return false;
        var size = element.Size;
        var center = element.Position + size / 2;
        geometry = new(center, element.IsVisible);
        return size.X > 0 && size.Y > 0 && float.IsFinite(center.X) && float.IsFinite(center.Y) && float.IsFinite(size.X) && float.IsFinite(size.Y);
    }

    private static bool InBounds(Vector2 point, Vector2 min, Vector2 max) =>
        point.X >= min.X && point.X <= max.X && point.Y >= min.Y && point.Y <= max.Y;

    private void CollectRoute(UiElementBase atlas, int totalChildren, GridPosition source, GridPosition target,
        Recruit recruit, int maps, Vector2 min, Vector2 max)
    {
        GridPosition previousGrid = source;
        Vector2? previous = null;
        (Vector2 Point, Vector2 Direction)? exit = null;
        var viewport = max - min;
        var maxRawEdgeLength = 0.55f * Math.Min(viewport.X, viewport.Y);

        foreach (var grid in this.routes.PathTo(target).Reverse().Select(edge => edge.To).Prepend(source))
        {
            var hasWidget = this.TryGetGeometry(atlas, totalChildren, grid, out var geometry);
            var estimated = !hasWidget || !geometry.Visible || !InBounds(geometry.Center, min, max);
            if (estimated && !this.projectionChecked)
            {
                this.frameProjection = this.ReadProjection(atlas, totalChildren, min, max);
                this.projectionChecked = true;
            }

            Vector2? center = !estimated ? geometry.Center : this.frameProjection?.Project(grid);
            if (center is null && hasWidget && !InBounds(geometry.Center, min, max))
                center = geometry.Center;

            if (center is not { } b) continue;

            if (previous is { } a && a != b &&
                (this.frameProjection is not null || Vector2.Distance(a, b) <= maxRawEdgeLength) &&
                TryClipSegment(a, b, min, max, out var start, out var end))
            {
                this.AddRouteSegment(previousGrid, grid, start, end);
                if (!InBounds(b, min, max))
                    exit = (end, Vector2.Normalize(b - a));
                else
                    exit = null;
            }

            if (grid == target && center is { } destination && InBounds(destination, min, max))
            {
                exit = null;
                if (estimated) this.continuations.Add((destination, Vector2.Zero, recruit, maps));
            }

            previousGrid = grid;
            previous = center;

        }

        if (exit is { } arrow)
        {
            var inset = Vector2.Min(new Vector2(2f), viewport / 2);
            var point = Vector2.Clamp(arrow.Point - arrow.Direction * 12f, min + inset, max - inset);
            this.continuations.Add((point, arrow.Direction, recruit, maps));
        }
    }

    private AtlasProjection? ReadProjection(UiElementBase atlas, int totalChildren, Vector2 min, Vector2 max)
    {
        var samples = new List<(GridPosition Grid, Vector2 Screen)>(24);
        var occupied = new HashSet<(int Column, int Row)>();
        var cellSize = (max - min) / new Vector2(6, 4);

        void Sample(GridPosition grid)
        {
            if (!this.TryGetGeometry(atlas, totalChildren, grid, out var node) ||
                !node.Visible || !InBounds(node.Center, min, max)) return;
            var cell = (node.Center - min) / cellSize;
            var bucket = (Math.Min((int)cell.X, 5), Math.Min((int)cell.Y, 3));
            if (occupied.Add(bucket)) samples.Add((grid, node.Center));
        }

        foreach (var anchor in this.projectionAnchors) Sample(anchor);
        if (samples.Count >= 12 && AtlasProjection.Fit(samples, cellSize.Length() * 0.4f) is { } cached) return cached;

        foreach (var grid in this.routes.Nodes.Keys)
        {
            if (samples.Count == 24) break;
            Sample(grid);
        }

        this.projectionAnchors.Clear();
        this.projectionAnchors.AddRange(samples.Select(sample => sample.Grid));
        return AtlasProjection.Fit(samples, cellSize.Length() * 0.4f);
    }

    private void AddRouteSegment(GridPosition from, GridPosition to, Vector2 start, Vector2 end)
    {
        if (this.drawnEdges.Add((from, to))) this.frameSegments.Add(new(start, end));
    }

    private static bool TryClipSegment(Vector2 start, Vector2 end, Vector2 min, Vector2 max,
        out Vector2 clippedStart, out Vector2 clippedEnd)
    {
        clippedStart = clippedEnd = default;
        var delta = end - start;
        var enter = 0f;
        var leave = 1f;
        if (!ClipAxis(start.X, delta.X, min.X, max.X, ref enter, ref leave) ||
            !ClipAxis(start.Y, delta.Y, min.Y, max.Y, ref enter, ref leave)) return false;
        clippedStart = start + delta * enter;
        clippedEnd = start + delta * leave;
        return enter < leave;
    }

    private static bool ClipAxis(float start, float delta, float min, float max, ref float enter, ref float leave)
    {
        if (delta == 0f) return start >= min && start <= max;
        var a = (min - start) / delta;
        var b = (max - start) / delta;
        enter = Math.Max(enter, Math.Min(a, b));
        leave = Math.Min(leave, Math.Max(a, b));
        return enter <= leave;
    }

    private static string RouteLabel(string name, int? maps) =>
        maps is int count ? $"{name} · {count} {(count == 1 ? "map" : "maps")}" : name;

    private void ReserveMarker(Vector2 center)
    {
        var padding = new Vector2(17f);
        this.occupiedLabels.Add(new(center - padding, center + padding));
    }

    private void TryDrawLabel(ImDrawListPtr draw, Vector2 center, string label, Vector2 min, Vector2 max,
        uint color, uint shadow)
    {
        var size = ImGui.CalcTextSize(label);
        var margin = new Vector2(6f, 4f);
        if (size.X + 2 * margin.X > max.X - min.X || size.Y + 2 * margin.Y > max.Y - min.Y) return;
        Span<Vector2> offsets =
        [
            new(-size.X / 2, -size.Y - 23f), new(-size.X / 2, 23f),
            new(24f, -size.Y / 2), new(-size.X - 24f, -size.Y / 2),
        ];

        foreach (var offset in offsets)
        {
            var position = Vector2.Clamp(center + offset, min + margin, max - size - margin);
            var bounds = new LabelBounds(position - margin, position + size + margin);
            if (this.occupiedLabels.Any(bounds.Overlaps)) continue;
            this.occupiedLabels.Add(bounds);
            draw.AddRectFilled(position - new Vector2(4, 2), position + size + new Vector2(4, 2), shadow, 3f);
            draw.AddText(position, color, label);
            return;
        }
    }
}
