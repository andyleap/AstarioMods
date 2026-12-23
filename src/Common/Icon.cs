extern alias UnityCore;
using System;
using Color = UnityCore::UnityEngine.Color;
using Texture2D = UnityCore::UnityEngine.Texture2D;

namespace AstarioMods.Common;

/// <summary>
/// A small line-art icon, described as strokes on a 24×24 grid (origin top-left) and rasterised white with soft edges
/// the first time it is drawn, so mods ship no image files.
/// </summary>
public sealed class Icon
{
    private const float Grid = 24, StrokeWidth = 2.4f;

    private readonly float[][] _strokes;
    private Texture2D? _texture;
    private int _size;

    /// <param name="strokes">Polylines, each a flat list x0, y0, x1, y1, …</param>
    public Icon(params float[][] strokes) => _strokes = strokes;

    /// <summary>The icon at <paramref name="size"/>×<paramref name="size"/> pixels. Call while drawing.</summary>
    internal Texture2D Texture(int size)
    {
        if (_texture != null && _size == size) return _texture;
        _size = size;
        _texture = new Texture2D(size, size);
        float unit = Grid / size; // grid units per pixel
        for (int py = 0; py < size; py++)
            for (int px = 0; px < size; px++)
            {
                float d = Distance((px + 0.5f) * unit, (py + 0.5f) * unit);
                float alpha = Math.Clamp((StrokeWidth / 2 - d) / unit + 0.5f, 0, 1);
                _texture.SetPixel(px, size - 1 - py, new Color(1, 1, 1, alpha)); // texture rows run bottom-up
            }
        _texture.Apply();
        return _texture;
    }

    private float Distance(float x, float y)
    {
        float best = float.MaxValue;
        foreach (var s in _strokes)
            for (int i = 0; i + 3 < s.Length; i += 2)
            {
                float dx = s[i + 2] - s[i], dy = s[i + 3] - s[i + 1];
                float t = Math.Clamp(((x - s[i]) * dx + (y - s[i + 1]) * dy) / Math.Max(1e-6f, dx * dx + dy * dy), 0, 1);
                float ex = x - s[i] - t * dx, ey = y - s[i + 1] - t * dy;
                best = Math.Min(best, MathF.Sqrt(ex * ex + ey * ey));
            }
        return best;
    }
}
