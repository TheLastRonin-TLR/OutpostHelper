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
}

public sealed class OutpostPlugin : PCore<OutpostSettings>
{
    internal const string OutpostMapId = "Conquerors_Endgame_Recruit";
    // Two bytes on a recruitment node: reserved byte, then ConquerorsAtlasRecruits row index.
    private const int RecruitRowOffset = 0x366;
    private const int MaxRouteMaps = 20;
    private readonly Dictionary<GridPosition, NodeGeometry> frameNodes = [];
    private readonly HashSet<(GridPosition From, GridPosition To)> drawnEdges = [];
    private readonly List<RouteSegment> frameSegments = [];
    private readonly Dictionary<(Vector2 Point, Vector2 Direction), HashSet<string>> continuations = [];
    private readonly Dictionary<GridPosition, HashSet<string>> startLabels = [];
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
    private readonly record struct RouteSegment(Vector2 Start, Vector2 End, bool Approximate);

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
            {
                var selected = this.Settings.Selected.Contains(unit);
                if (!ImGui.Checkbox(unit, ref selected)) continue;
                if (selected) this.Settings.Selected.Add(unit);
                else this.Settings.Selected.Remove(unit);
            }
            ImGui.PopID();
        }

        ImGui.TextDisabled($"Recruitment outposts: {this.outposts.Count}");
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

        draw.PushClipRect(min, max, true);
        try
        {
            foreach (var (node, recruit) in this.outposts)
            {
                if (!this.Settings.Selected.Contains(recruit.Name)) continue;
                var target = AtlasRoutes.Key(node);
                if (!this.routes.TryGetStart(target, out var source, out var maps) || maps is < 1 or > MaxRouteMaps) continue;
                this.CollectRoute(atlas, totalChildren, source, target, RouteLabel(recruit, maps), min, max);
                if (!this.startLabels.TryGetValue(source, out var labels))
                    this.startLabels[source] = labels = new(StringComparer.Ordinal);
                labels.Add(RouteLabel(recruit, maps));
            }

            foreach (var segment in this.frameSegments)
                DrawSegment(draw, segment, shadow, 5f);
            foreach (var segment in this.frameSegments)
                DrawSegment(draw, segment, color, 2.4f);

            foreach (var (node, recruit) in this.outposts)
            {
                if (!this.Settings.Selected.Contains(recruit.Name)) continue;
                if (!this.TryGetGeometry(atlas, totalChildren, AtlasRoutes.Key(node), out var geometry) ||
                    !geometry.Visible || !InBounds(geometry.Center, min, max)) continue;
                var center = geometry.Center;
                draw.AddCircle(center, 16f, color, 24, 2f);
                var label = this.routes.TryGetStart(AtlasRoutes.Key(node), out _, out var maps)
                    ? RouteLabel(recruit, maps)
                    : recruit.Label;
                DrawLabel(draw, center, label, min, max, color, shadow, above: true);
            }

            foreach (var (source, labels) in this.startLabels)
            {
                if (!this.TryGetGeometry(atlas, totalChildren, source, out var geometry) ||
                    !geometry.Visible || !InBounds(geometry.Center, min, max)) continue;
                var center = geometry.Center;
                draw.AddCircleFilled(center, 5f, color, 12);
                DrawLabel(draw, center, string.Join("\n", labels.Order(StringComparer.Ordinal)), min, max,
                    color, shadow, above: false);
            }

            foreach (var ((point, direction), labels) in this.continuations)
            {
                if (direction != Vector2.Zero)
                {
                    var normal = new Vector2(-direction.Y, direction.X);
                    var basePoint = point - direction * 13f;
                    draw.AddTriangleFilled(point, basePoint + normal * 6f, basePoint - normal * 6f, color);
                }

                else draw.AddCircle(point, 16f, color, 24, 2f);

                DrawLabel(draw, point, string.Join("\n", labels.Order(StringComparer.Ordinal)), min, max, color, shadow, above: true);
            }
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
        string label, Vector2 min, Vector2 max)
    {
        GridPosition previousGrid = source;
        Vector2? previous = null;
        var previousEstimated = false;
        var skipped = false;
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

            if (center is not { } b)
            {
                skipped = true;
                continue;
            }

            if (previous is { } a && a != b &&
                (this.frameProjection is not null || Vector2.Distance(a, b) <= maxRawEdgeLength) &&
                TryClipSegment(a, b, min, max, out var start, out var end))
            {
                this.AddRouteSegment(previousGrid, grid, start, end, approximate: previousEstimated || estimated || skipped);
                if (!InBounds(b, min, max))
                    exit = (end, Vector2.Normalize(b - a));
                else
                    exit = null;
            }

            if (grid == target && center is { } destination && InBounds(destination, min, max))
            {
                exit = null;
                if (estimated) this.AddContinuation(destination, Vector2.Zero, label);
            }

            previousGrid = grid;
            previous = center;
            previousEstimated = estimated;
            skipped = false;
        }

        if (exit is { } arrow)
        {
            var inset = Vector2.Min(new Vector2(2f), viewport / 2);
            var point = Vector2.Clamp(arrow.Point - arrow.Direction * 12f, min + inset, max - inset);
            this.AddContinuation(point, arrow.Direction, label);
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

    private void AddContinuation(Vector2 point, Vector2 direction, string label)
    {
        if (!this.continuations.TryGetValue((point, direction), out var labels))
            this.continuations[(point, direction)] = labels = new(StringComparer.Ordinal);
        labels.Add(label);
    }

    private void AddRouteSegment(GridPosition from, GridPosition to, Vector2 start, Vector2 end, bool approximate)
    {
        if (this.drawnEdges.Add((from, to))) this.frameSegments.Add(new(start, end, approximate));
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

    private static void DrawSegment(ImDrawListPtr draw, RouteSegment segment, uint color, float thickness)
    {
        if (!segment.Approximate)
        {
            draw.AddLine(segment.Start, segment.End, color, thickness);
            return;
        }

        var delta = segment.End - segment.Start;
        var length = delta.Length();
        for (var offset = 0f; offset < length; offset += 12f)
        {
            var start = segment.Start + delta * (offset / length);
            var end = segment.Start + delta * (Math.Min(offset + 6f, length) / length);
            draw.AddLine(start, end, color, thickness);
        }
    }

    private static string RouteLabel(Recruit recruit, int maps) =>
        $"{recruit.Label} · {maps} {(maps == 1 ? "map" : "maps")}";

    private static void DrawLabel(ImDrawListPtr draw, Vector2 center, string label, Vector2 min, Vector2 max,
        uint color, uint shadow, bool above)
    {
        var size = ImGui.CalcTextSize(label);
        var x = Math.Max(min.X + 4, Math.Min(center.X - size.X / 2, max.X - size.X - 4));
        var y = above || center.Y + size.Y + 17 > max.Y ? center.Y - size.Y - 20 : center.Y + 13;
        if (y < min.Y + 2) y = center.Y + 13;
        var position = new Vector2(x, y);
        draw.AddRectFilled(position - new Vector2(4, 2), position + size + new Vector2(4, 2), shadow, 3f);
        draw.AddText(position, color, label);
    }
}
