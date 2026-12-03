namespace Xertrov.Draw3D.Api;

/// <summary>How a draw relates to the game's depth buffer.</summary>
public enum DepthMode {
    /// <summary>Hidden behind the world; writes no depth (the default).</summary>
    Test = 0,
    /// <summary>Hidden behind the world and writes depth, so later draw3d geometry is hidden behind it. For solid
    ///     shapes and meshes.</summary>
    TestWrite = 1,
    /// <summary>Visible parts drawn normally, hidden parts drawn dimmed (two passes): "see through walls".</summary>
    XRay = 2,
    /// <summary>Ignores depth: always on top of the world (still under the UI).</summary>
    Always = 3,
}

/// <summary>How a draw blends with what is behind it.</summary>
public enum BlendMode {
    /// <summary>Straight-alpha blending (the default).</summary>
    Alpha = 0,
    /// <summary>No blending; alpha is ignored.</summary>
    Opaque = 1,
    /// <summary>Adds colour × alpha: glows and beams.</summary>
    Additive = 2,
    /// <summary>Premultiplied alpha (colour already multiplied by alpha, e.g. some textures).</summary>
    Premultiplied = 3,
}

/// <summary>Where in the game's frame a draw happens.</summary>
public enum Layer {
    /// <summary>With the world: after the game's 3D geometry, before effects and post-processing, so fades, blur
    ///     and the pause darkening apply as to the world. The default for shapes and lines.</summary>
    World = 0,
    /// <summary>After the game's post-processing and before its UI: crisp, not blurred. Still hidden behind the world
    ///     (depth-tested) and under the menus. The default for text, labels and icons.</summary>
    AfterPost = 1,
    /// <summary>Over everything, including the game's UI, with no depth test: for debug text that must always be
    ///     readable.</summary>
    Overlay = 2,
}

/// <summary>Whether a line width, point size or text size is in screen pixels or world units.</summary>
public enum SizeMode {
    /// <summary>draw3d pixels: pixels of a 1080-line picture, scaled with the game's render height (a 2 px line is
    ///     4 render pixels at 2160 lines), so a draw looks the same at any resolution and any distance (the
    ///     default).</summary>
    Pixels = 0,
    /// <summary>World units: smaller with distance, like the game's own geometry.</summary>
    World = 1,
}

/// <summary>Shading for solid shapes and meshes.</summary>
public enum Lighting {
    /// <summary>Flat colour (the default).</summary>
    Unlit = 0,
    /// <summary>A light from the camera's direction plus ambient, enough to read a shape's form.</summary>
    SimpleLit = 1,
}

/// <summary>Which triangle faces are skipped.</summary>
public enum CullMode {
    /// <summary>Both faces drawn (the default).</summary>
    None = 0,
    /// <summary>Faces pointing away from the camera skipped.</summary>
    Back = 1,
    /// <summary>Faces pointing at the camera skipped.</summary>
    Front = 2,
}

/// <summary>Horizontal alignment of text on its anchor point.</summary>
public enum TextAlign {
    /// <summary>Centred on the anchor (the default).</summary>
    Centre = 0,
    /// <summary>Starts at the anchor.</summary>
    Left = 1,
    /// <summary>Ends at the anchor.</summary>
    Right = 2,
}

/// <summary>The state of draw3d.</summary>
public enum Draw3DStatus {
    /// <summary>Loaded; the renderer starts with the first 3D frame.</summary>
    Starting = 0,
    /// <summary>Drawing.</summary>
    Ready = 1,
    /// <summary>The renderer stopped after an error; <see cref="IDraw3D.StatusReason"/> says why. Calls still work
    ///     and draw nothing.</summary>
    Unavailable = 2,
    /// <summary>Turned off in the settings (live: switching it back on returns to <see cref="Ready"/>, or
    ///     <see cref="Starting"/> before the first frame). Frame sources are not called; the camera stays current.</summary>
    Disabled = 3,
}

/// <summary>What an <see cref="Anchor"/> follows.</summary>
public enum AnchorKind {
    /// <summary>A fixed position in game space.</summary>
    Position = 0,
    /// <summary>The player character in the field.</summary>
    Player = 1,
    /// <summary>A character by its slot in the game's character array (field actors, spawned actors, battle
    ///     actors).</summary>
    Actor = 2,
    /// <summary>A battle party character by battle slot, which is the character id (0 Tidus, 1 Yuna, 2 Auron, 3
    ///     Kimahri, 4 Wakka, 5 Lulu, 6 Rikku, 7 Seymour, aeons above), not the front-line position.</summary>
    PartyMember = 3,
    /// <summary>A battle enemy slot (0 to 7).</summary>
    Enemy = 4,
    /// <summary>A character by the address of its slot in the game's character array (<see cref="Anchor.Address"/>),
    ///     for mods that spawn or hold characters by pointer.</summary>
    ActorAt = 5,
}
