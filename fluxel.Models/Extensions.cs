using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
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

    public static bool TryFind<T>(this IEnumerable<T> query, [NotNullWhen(true)] out T? t, Func<T, bool> match) where T : class
    {
        t = query.FirstOrDefault(match);
        return t != null;
    }

    public static uint ToRGBA(this Color4 color)
    {
        Colour4 c = color;
        return c.ToRGBA();
    }
}
