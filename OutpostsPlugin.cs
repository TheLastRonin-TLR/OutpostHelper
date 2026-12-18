namespace MarakethOutposts;

using System.Numerics;
using System.Text.Json;
using System.Text.RegularExpressions;
using GameHelper;
using GameHelper.Plugin;
using GameHelper.RemoteObjects.States.InGameStateObjects;
using GameHelper.RemoteObjects.UiElement;
using ImGuiNET;

public sealed class OutpostSettings : IPSettings
{
    public HashSet<string> Selected { get; set; } = new(OutpostPlugin.Roster, StringComparer.OrdinalIgnoreCase);
    public bool ShowUnknown { get; set; }
}

public sealed class OutpostPlugin : PCore<OutpostSettings>
{
    internal static readonly string[] Roster =
    [
        "Faridun Spearwoman", "Faridun Javelineer", "Faridun Swordsman",
        "Faridun Tormentor", "Serpent Clan", "Chained Chimera",
    ];

    private const string OutpostMapId = "Conquerors_Endgame_Recruit";
    private static readonly Regex Markup = new(@"<[^>]*>|[{}]", RegexOptions.CultureInvariant);
    private readonly Dictionary<(int X, int Y), Recruit> recruits = [];
    private AtlasMapNode[] outposts = [];
    private nint atlasAddress;
    private uint gamePid;
    private int atlasChildren;
    private long refreshAt;
    private Observation? lastTooltip;
    private nint tooltipNode;
    private long tooltipSince;
    private string SettingsPath => Path.Combine(this.DllDirectory, "config", "settings.json");

    private sealed record Recruit(string Name, string Grade)
    {
        public string Label => this.Grade.Length == 0 ? this.Name : $"{this.Grade} {this.Name}";
    }

    private sealed record Observation(nint Panel, Recruit Recruit);

    public override void OnDisable() => this.ClearTooltip();

    public override void OnEnable(bool isGameOpened)
    {
        if (!File.Exists(this.SettingsPath)) return;
        try { this.Settings = JsonSerializer.Deserialize<OutpostSettings>(File.ReadAllText(this.SettingsPath)) ?? new(); }
        catch (JsonException) { this.Settings = new(); }
        this.Settings.Selected = new(this.Settings.Selected ?? [], StringComparer.OrdinalIgnoreCase);
    }

    public override void SaveSettings()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(this.SettingsPath)!);
        File.WriteAllText(this.SettingsPath, JsonSerializer.Serialize(this.Settings));
    }

    public override void DrawSettings()
    {
        ImGui.TextWrapped("Hover over a Recruitment Outpost until its recruits are shown. Known outposts stay marked while you browse the Atlas.");
        if (ImGui.Button("Select all")) this.Settings.Selected.UnionWith(Roster);
        ImGui.SameLine();
        if (ImGui.Button("Clear selection")) this.Settings.Selected.Clear();
        foreach (var unit in Roster)
        {
            var selected = this.Settings.Selected.Contains(unit);
            if (!ImGui.Checkbox(unit, ref selected)) continue;
            if (selected) this.Settings.Selected.Add(unit);
            else this.Settings.Selected.Remove(unit);
        }

        var unknown = this.Settings.ShowUnknown;
        if (ImGui.Checkbox("Show outposts with unknown recruits", ref unknown)) this.Settings.ShowUnknown = unknown;
        ImGui.TextDisabled($"Identified outposts: {this.recruits.Count}");
    }

    public override void DrawUI()
    {
        var pid = Core.Process.Pid;
        if (pid != this.gamePid)
        {
            this.gamePid = pid;
            this.recruits.Clear();
            this.atlasAddress = 0;
        }

        var ui = Core.States.InGameStateObject.GameUi;
        var atlas = ui.Atlas;
        if (!Core.Process.Foreground || atlas.Address == 0 || !atlas.IsVisible)
        {
            this.ClearTooltip();
            return;
        }

        var time = Environment.TickCount64;
        if (atlas.Address != this.atlasAddress)
        {
            this.atlasAddress = atlas.Address;
            this.recruits.Clear();
            this.refreshAt = 0;
            this.ClearTooltip();
        }
        if (time >= this.refreshAt || atlas.TotalChildrens != this.atlasChildren)
        {
            this.outposts = ui.AtlasMaps.Where(node => node.MapId == OutpostMapId).ToArray();
            this.atlasChildren = atlas.TotalChildrens;
            this.refreshAt = time + 400;
        }

        var min = atlas.Position;
        var max = min + atlas.Size;
        var mouse = ImGui.GetMousePos();
        var draw = ImGui.GetBackgroundDrawList();
        AtlasMapNode? hovered = null;
        var hoverCount = 0;
        var clip = ImGui.GetIO().DisplaySize;
        var gold = ImGui.GetColorU32(new Vector4(1f, 0.74f, 0.29f, 1f));
        var muted = ImGui.GetColorU32(new Vector4(0.72f, 0.70f, 0.65f, 1f));
        var shadow = ImGui.GetColorU32(new Vector4(0.06f, 0.04f, 0.03f, 0.92f));

        foreach (var outpost in this.outposts)
        {
            if (outpost.Index < 0 || outpost.Index >= this.atlasChildren ||
                atlas[outpost.Index] is not { IsVisible: true } element ||
                element.Address != outpost.Address) continue;
            var pos = element.Position;
            var size = element.Size;
            var center = pos + size * 0.5f;
            if (size.X <= 0 || size.Y <= 0 || center.X < Math.Max(min.X, 0) || center.Y < Math.Max(min.Y, 0) ||
                center.X > Math.Min(max.X, clip.X) || center.Y > Math.Min(max.Y, clip.Y)) continue;
            if (mouse.X >= pos.X && mouse.X <= pos.X + size.X && mouse.Y >= pos.Y && mouse.Y <= pos.Y + size.Y)
            {
                hovered = outpost;
                hoverCount++;
            }

            if (this.recruits.TryGetValue(Key(outpost), out var recruit))
            {
                if (!this.Settings.Selected.Contains(recruit.Name)) continue;
                var label = recruit.Label;
                var labelSize = ImGui.CalcTextSize(label);
                var labelPosition = center + new Vector2(-labelSize.X * 0.5f, -size.Y * 0.5f - labelSize.Y - 5);
                draw.AddCircle(center, Math.Clamp(Math.Max(size.X, size.Y) * 0.43f, 11f, 34f), gold, 24, 2f);
                draw.AddRectFilled(labelPosition - new Vector2(4, 2), labelPosition + labelSize + new Vector2(4, 2), shadow, 3f);
                draw.AddText(labelPosition, gold, label);
            }
            else if (this.Settings.ShowUnknown)
            {
                draw.AddCircle(center, 10f, muted, 16, 1.5f);
            }
        }

        this.Observe(hoverCount == 1 ? hovered : null, ui.WorldMapContainer, time);
    }

    private void Observe(AtlasMapNode? hovered, UiElementBase? map, long now)
    {
        var tooltip = ReadRecruit(map);
        if (tooltip == null)
        {
            this.ClearTooltip();
            return;
        }

        // The old tooltip can outlive the cursor leaving its node. Only bind a new observation
        // when the game actually shows or changes the tooltip while the cursor is over a node.
        if (tooltip != this.lastTooltip)
        {
            this.lastTooltip = tooltip;
            this.tooltipNode = hovered?.Address ?? 0;
            this.tooltipSince = now;
        }
        if (hovered == null || hovered.Address != this.tooltipNode) return;
        if (now - this.tooltipSince >= 200) this.recruits[Key(hovered)] = tooltip.Recruit;
    }

    private void ClearTooltip()
    {
        this.lastTooltip = null;
        this.tooltipNode = 0;
    }

    private static (int X, int Y) Key(AtlasMapNode node) => (node.GridPosition.X, node.GridPosition.Y);

    private static Observation? ReadRecruit(UiElementBase? map)
    {
        if (map?[20] is not { IsVisible: true } tooltip || tooltip[1] is not { IsVisible: true } panel ||
            panel[0] is not { IsVisible: true } title ||
            panel[10] is not { IsVisible: true } line) return null;
        if (!ReadLabel(title).Equals("Recruitment Outpost", StringComparison.OrdinalIgnoreCase)) return null;
        var recruit = ParseRecruit(ReadLabel(line));
        return recruit == null ? null : new(panel.Address, recruit);
    }

    private static string ReadLabel(UiElementBase element) =>
        Markup.Replace(UiElementBase.ReadLabelText(element.Address) ?? string.Empty, string.Empty).Trim();

    private static Recruit? ParseRecruit(string text)
    {
        if (!text.StartsWith("Recruits:", StringComparison.OrdinalIgnoreCase)) return null;
        var listed = text[9..].Trim();
        foreach (var name in Roster)
        {
            if (listed.Equals(name, StringComparison.OrdinalIgnoreCase)) return new(name, string.Empty);
            if (listed.Equals($"Veteran {name}", StringComparison.OrdinalIgnoreCase)) return new(name, "Veteran");
            if (listed.Equals($"Elite {name}", StringComparison.OrdinalIgnoreCase)) return new(name, "Elite");
        }
        return null;
    }
}
