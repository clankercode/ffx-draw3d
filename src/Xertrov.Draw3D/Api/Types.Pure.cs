using System.Numerics;

namespace Xertrov.Draw3D.Api;

/// <summary>A ray in game space (y down). <see cref="Direction"/> is unit length.</summary>
public readonly record struct Ray3 {
    /// <summary>Where the ray starts (for a screen ray: on the camera's near plane).</summary>
    public Vector3 Origin { get; init; }
    /// <summary>The unit direction.</summary>
    public Vector3 Direction { get; init; }

    /// <summary>The point <paramref name="t"/> units along the ray.</summary>
    public Vector3 At(float t) => Origin + Direction * t;
}

/// <summary>What kind of scene the camera shows.</summary>
public enum SceneKind {
    /// <summary>No 3D scene: title, loading, an FMV, or a scene draw3d does not recognise.</summary>
    Other = 0,
    /// <summary>A real-time 3D field map.</summary>
    Field3D = 1,
    /// <summary>A field map drawn over a pre-rendered background (the game's 2D rooms).</summary>
    Field2D = 2,
    /// <summary>A battle, from its first frame to its fade-out: the opening camera, the fight with its summon,
    ///     overdrive and ending cameras, and the closing camera and fanfare. The swirl into a battle is still the
    ///     field.</summary>
    Battle = 3,
}

/// <summary>An axis-aligned rectangle in pixels (origin top left, y down).</summary>
public readonly record struct ScreenRect {
    /// <summary>Left edge.</summary>
    public float X { get; init; }
    /// <summary>Top edge.</summary>
    public float Y { get; init; }
    /// <summary>Width.</summary>
    public float Width { get; init; }
    /// <summary>Height.</summary>
    public float Height { get; init; }

    /// <summary>The top-left corner.</summary>
    public Vector2 Position => new(X, Y);
    /// <summary>Width and height.</summary>
    public Vector2 Size => new(Width, Height);
}
