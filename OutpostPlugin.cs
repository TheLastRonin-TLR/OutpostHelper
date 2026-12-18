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
    private readonly Dictionary<GridPosition, NodeGeometry> frameNodes = [];
    private readonly HashSet<(GridPosition From, GridPosition To)> drawnEdges = [];
    private readonly Dictionary<GridPosition, HashSet<string>> startLabels = [];
    private nint atlasAddress;
    private AtlasRoutes routes = new([]);
    private List<(AtlasMapNode Node, Recruit Recruit)> outposts = [];
    private long refreshAt;
    private string SettingsPath => Path.Combine(this.DllDirectory, "config", "settings.json");

    private readonly record struct NodeGeometry(Vector2 Center, float Extent);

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
            return;
        }

        var display = ImGui.GetIO().DisplaySize;
        var min = Vector2.Max(atlas.Position, Vector2.Zero);
        var max = Vector2.Min(atlas.Position + atlas.Size, display);
        if (min.X >= max.X || min.Y >= max.Y) return;

        var totalChildren = atlas.TotalChildrens;
        var now = Environment.TickCount64;
        if (this.atlasAddress != atlas.Address || now >= this.refreshAt)
        {
            this.Refresh(ui.AtlasMaps, ui.AtlasOceanButtons, node => TryReadGeometry(atlas, totalChildren, node, out var geometry) &&
                InBounds(geometry.Center, min + new Vector2(48, 85), max - new Vector2(48, 135)));
            this.atlasAddress = atlas.Address;
            this.refreshAt = now + 350;
        }

        var draw = ImGui.GetBackgroundDrawList();
        var color = ImGui.GetColorU32(new Vector4(1f, 0.74f, 0.29f, 1f));
        var shadow = ImGui.GetColorU32(new Vector4(0.06f, 0.04f, 0.03f, 0.92f));
        this.frameNodes.Clear();
        this.drawnEdges.Clear();
        this.startLabels.Clear();

        draw.PushClipRect(min, max, true);
        try
        {
            foreach (var (node, recruit) in this.outposts)
            {
                if (!this.Settings.Selected.Contains(recruit.Name)) continue;
                var target = AtlasRoutes.Key(node);
                if (!this.routes.TryGetStart(target, out var source, out var maps) || maps == 0) continue;
                foreach (var edge in this.routes.PathTo(target))
                {
                    if (!this.drawnEdges.Add(edge) ||
                        !this.TryGetGeometry(atlas, totalChildren, edge.From, out var start) ||
                        !this.TryGetGeometry(atlas, totalChildren, edge.To, out var end) ||
                        !IsDrawableEdge(start.Center, start.Extent, end.Center, end.Extent, min, max)) continue;
                    draw.AddLine(start.Center, end.Center, shadow, 5f);
                    draw.AddLine(start.Center, end.Center, color, 2.4f);
                }
                if (!this.startLabels.TryGetValue(source, out var labels))
                    this.startLabels[source] = labels = new(StringComparer.Ordinal);
                labels.Add(RouteLabel(recruit, maps));
            }

            foreach (var (node, recruit) in this.outposts)
            {
                if (!this.Settings.Selected.Contains(recruit.Name)) continue;
                if (!this.TryGetGeometry(atlas, totalChildren, AtlasRoutes.Key(node), out var geometry) ||
                    !InBounds(geometry.Center, min, max)) continue;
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
                    !InBounds(geometry.Center, min, max)) continue;
                var center = geometry.Center;
                draw.AddCircleFilled(center, 5f, color, 12);
                DrawLabel(draw, center, string.Join("\n", labels.Order(StringComparer.Ordinal)), min, max,
                    color, shadow, above: false);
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
            atlas[node.Index] is not { IsVisible: true } element || element.Address != node.Address) return false;
        var size = element.Size;
        var center = element.Position + size / 2;
        geometry = new(center, Math.Max(size.X, size.Y));
        return size.X > 0 && size.Y > 0 && float.IsFinite(center.X) && float.IsFinite(center.Y) && float.IsFinite(geometry.Extent);
    }

    private static bool InBounds(Vector2 point, Vector2 min, Vector2 max) =>
        point.X >= min.X && point.X <= max.X && point.Y >= min.Y && point.Y <= max.Y;

    private static bool IsDrawableEdge(Vector2 start, float startExtent, Vector2 end, float endExtent,
        Vector2 min, Vector2 max)
    {
        if (!InBounds(start, min, max) || !InBounds(end, min, max)) return false;
        // A stale widget transform can still yield two finite points far too far apart for one Atlas edge.
        var viewport = max - min;
        var maxLength = Math.Min(7.5f * Math.Max(startExtent, endExtent), 0.55f * Math.Min(viewport.X, viewport.Y));
        return Vector2.DistanceSquared(start, end) <= maxLength * maxLength;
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
