using System.Diagnostics.CodeAnalysis;
using Microsoft.EntityFrameworkCore;
using osu.Framework.Graphics;
using osuTK.Graphics;

namespace fluxel.Models;

public static partial class Extensions
{
    public static bool TryFind<T>(this DbSet<T> set, [NotNullWhen(true)] out T? t, params object?[]? keyValues) where T : class
    {
        t = set.Find(keyValues);
        return t != null;
    }

    public static uint ToRGBA(this Color4 color)
    {
        Colour4 c = color;
        return c.ToRGBA();
    }
}
