namespace OutpostHelper;

using System.Numerics;
using GridPosition = (int X, int Y);

internal readonly record struct AtlasProjection(Vector2 GridOrigin, Vector2 ScreenOrigin, Vector2 AxisX, Vector2 AxisY)
{
    internal Vector2 Project(GridPosition grid)
    {
        var delta = new Vector2(grid.X, grid.Y) - this.GridOrigin;
        return this.ScreenOrigin + delta.X * this.AxisX + delta.Y * this.AxisY;
    }

    internal static AtlasProjection? Fit(IReadOnlyList<(GridPosition Grid, Vector2 Screen)> samples, float maxError)
    {
        if (samples.Count < 6) return null;
        var gridSum = Vector2.Zero;
        var screenSum = Vector2.Zero;
        foreach (var (grid, screen) in samples)
        {
            gridSum += new Vector2(grid.X, grid.Y);
            screenSum += screen;
        }

        var gridOrigin = gridSum / samples.Count;
        var screenOrigin = screenSum / samples.Count;
        var xx = 0f;
        var xy = 0f;
        var yy = 0f;
        var sx = Vector2.Zero;
        var sy = Vector2.Zero;
        foreach (var (grid, screen) in samples)
        {
            var delta = new Vector2(grid.X, grid.Y) - gridOrigin;
            var position = screen - screenOrigin;
            xx += delta.X * delta.X;
            xy += delta.X * delta.Y;
            yy += delta.Y * delta.Y;
            sx += delta.X * position;
            sy += delta.Y * position;
        }

        var determinant = xx * yy - xy * xy;
        if (determinant <= 0.001f * xx * yy) return null;
        var model = new AtlasProjection(gridOrigin, screenOrigin, (yy * sx - xy * sy) / determinant,
            (xx * sy - xy * sx) / determinant);
        var squaredError = 0f;
        foreach (var (grid, screen) in samples)
            squaredError += Vector2.DistanceSquared(model.Project(grid), screen);

        return squaredError / samples.Count <= maxError * maxError ? model : null;
    }
}