namespace OutpostHelper;

using GameHelper.RemoteObjects.States.InGameStateObjects;
using GridPosition = (int X, int Y);

internal sealed class AtlasRoutes
{
    private readonly Dictionary<GridPosition, List<GridPosition>> neighbors = [];
    private readonly Dictionary<GridPosition, GridPosition> previous = [];
    private readonly HashSet<GridPosition> sources = [];

    internal IReadOnlyDictionary<GridPosition, AtlasMapNode> Nodes { get; }

    internal AtlasRoutes(IReadOnlyList<AtlasMapNode> maps)
    {
        var nodes = new Dictionary<GridPosition, AtlasMapNode>();
        foreach (var node in maps)
            nodes.TryAdd(Key(node), node);
        this.Nodes = nodes;

        foreach (var grid in nodes.Keys)
            this.neighbors[grid] = [];

        var queue = new Queue<GridPosition>();
        foreach (var (grid, node) in nodes)
        {
            foreach (var position in node.ConnectedGridPositions)
            {
                var connected = (position.X, position.Y);
                if (connected == grid || !this.neighbors.TryGetValue(connected, out var other)) continue;
                this.neighbors[grid].Add(connected);
                other.Add(grid);
            }
            if (node.State != AtlasMapNodeState.AccessibleNow || CannotPass(node)) continue;
            this.sources.Add(grid);
            queue.Enqueue(grid);
        }

        while (queue.TryDequeue(out var grid))
        {
            if (CannotPass(nodes[grid])) continue;
            foreach (var connected in this.neighbors[grid])
            {
                if (this.sources.Contains(connected) || !this.previous.TryAdd(connected, grid)) continue;
                queue.Enqueue(connected);
            }
        }
    }

    internal IEnumerable<(GridPosition From, GridPosition To)> PathTo(GridPosition target)
    {
        while (this.previous.TryGetValue(target, out var from))
        {
            yield return (from, target);
            target = from;
        }
    }

    internal static GridPosition Key(AtlasMapNode node) => (node.GridPosition.X, node.GridPosition.Y);

    private static bool CannotPass(AtlasMapNode node) =>
        node.MapId is OutpostPlugin.OutpostMapId or "MapUniqueReactor_04";
}
