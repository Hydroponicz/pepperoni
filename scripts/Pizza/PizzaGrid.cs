using Godot;

namespace Pepperoni;

/// <summary>
/// A square grid lying in the pizza's local XZ plane (meters). Dough height,
/// sauce amount and cheese pile all live on the same grid, so any system can
/// ask "how high is the pizza surface here?" with one bilinear lookup.
/// Row index = Z, column index = X. Matches the UVs used by dough.gdshader.
/// </summary>
public sealed class PizzaGrid
{
    public readonly int Size;
    public readonly float Extent; // half-width in meters

    public PizzaGrid(int size, float extent)
    {
        Size = size;
        Extent = extent;
    }

    public int Count => Size * Size;
    public float CellSize => 2f * Extent / Size;

    /// <summary>Local XZ (meters) to continuous grid coordinates (cell centers sit at i + 0.5).</summary>
    public Vector2 LocalToGrid(Vector2 xz) => (xz / (2f * Extent) + new Vector2(0.5f, 0.5f)) * Size;

    public Vector2 CellCenter(int x, int y) =>
        (new Vector2(x + 0.5f, y + 0.5f) / Size - new Vector2(0.5f, 0.5f)) * (2f * Extent);

    public bool InBounds(int x, int y) => x >= 0 && y >= 0 && x < Size && y < Size;
    public int Index(int x, int y) => y * Size + x;

    public bool TryCell(Vector2 xz, out int index)
    {
        Vector2 g = LocalToGrid(xz);
        int x = Mathf.FloorToInt(g.X), y = Mathf.FloorToInt(g.Y);
        index = InBounds(x, y) ? Index(x, y) : -1;
        return index >= 0;
    }

    public float Sample(float[] field, Vector2 xz)
    {
        Vector2 g = LocalToGrid(xz) - new Vector2(0.5f, 0.5f);
        int x0 = Mathf.FloorToInt(g.X), y0 = Mathf.FloorToInt(g.Y);
        float fx = g.X - x0, fy = g.Y - y0;
        float a = Get(field, x0, y0), b = Get(field, x0 + 1, y0);
        float c = Get(field, x0, y0 + 1), d = Get(field, x0 + 1, y0 + 1);
        return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
    }

    private float Get(float[] f, int x, int y) => InBounds(x, y) ? f[Index(x, y)] : 0f;
}
