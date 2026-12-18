namespace OutpostHelper;

using GameHelper.RemoteObjects.States.InGameStateObjects;
using GridPosition = (int X, int Y);

internal sealed class AtlasRoutes
{
    private readonly Dictionary<GridPosition, GridPosition> previous = [];

    internal IReadOnlyDictionary<GridPosition, AtlasMapNode> Nodes { get; }

    internal AtlasRoutes(IReadOnlyList<AtlasMapNode> maps, IReadOnlySet<GridPosition>? unchartedChunks = null,
        Func<AtlasMapNode, bool>? isVisibleStart = null)
    {
        var nodes = new Dictionary<GridPosition, AtlasMapNode>();
        foreach (var node in maps)
        {
            var grid = Key(node);
            // The client materializes preview nodes before their Uncharted Waters ship is activated.
            if (unchartedChunks?.Contains(Chunk(grid)) != true) nodes.TryAdd(grid, node);
        }
        this.Nodes = nodes;

        var queue = new Queue<GridPosition>();
        var visited = new HashSet<GridPosition>();
        var sources = nodes.Values
            .Where(node => node.State == AtlasMapNodeState.AccessibleNow && IsPlayable(node))
            .OrderByDescending(node => isVisibleStart?.Invoke(node) ?? false);
        foreach (var node in sources)
            if (visited.Add(Key(node))) queue.Enqueue(Key(node));

        while (queue.TryDequeue(out var grid))
        {
            foreach (var position in nodes[grid].ConnectedGridPositions)
            {
                var connected = (position.X, position.Y);
                if (!nodes.TryGetValue(connected, out var next) || !visited.Add(connected)) continue;
                if (next.MapId == OutpostPlugin.OutpostMapId || IsPlayable(next))
                    this.previous.Add(connected, grid);
                if (IsPlayable(next) && next.State != AtlasMapNodeState.CompletedBase) queue.Enqueue(connected);
            }
        }
    }

    internal bool TryGetStart(GridPosition target, out GridPosition start, out int mapsToClear)
    {
        foreach (var position in this.Nodes[target].ConnectedGridPositions)
        {
            var neighbor = (position.X, position.Y);
            if (!this.Nodes.TryGetValue(neighbor, out var map) ||
                !IsPlayable(map) || map.State != AtlasMapNodeState.CompletedBase) continue;
            start = target;
            mapsToClear = 0;
            return true;
        }
        start = target;
        mapsToClear = 0;
        foreach (var edge in this.PathTo(target))
        {
            start = edge.From;
            mapsToClear++;
        }
        return mapsToClear > 0;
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

    internal static GridPosition Chunk(GridPosition grid) => (grid.X >> 4, grid.Y >> 4);

    private static bool IsPlayable(AtlasMapNode node) =>
        node.MapId is not ("" or OutpostPlugin.OutpostMapId or "MapUniqueReactor_04" or "PlayerAtlasHideout");
}
