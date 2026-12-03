namespace Xertrov.Draw3D.Game;

/// <summary>The scene colour and depth views for the AfterPost layer, read from the post-process manager on the main
///     thread (ff33 research section 8, V). pm+0x8c and pm+0x90 point at Phyre render targets: byte +4 is the kind
///     (0 = 2D), +0x10 the render target view, +0x14 the depth-stencil view (<c>PRenderTargetD3D11_createViews</c>
///     0x00591460, <c>PRendererD3D11_bindRenderTargets</c> 0x0058c830); <c>[rt]</c> is the texture.</summary>
internal static class SceneTargets {
    /// <summary>The render target view of the colour target <paramref name="target"/>; 0 when it has none (not 2D, or
    ///     never bound as a render target).</summary>
    public static nint ColourView(IGameMemory mem, nint target) => View(mem, target, GameAddresses.TARGET_RTV);

    /// <summary>Whether the render target <paramref name="target"/> is multisampled (byte +5; MSAA on).</summary>
    public static bool Multisampled(IGameMemory mem, nint target) =>
        target != 0 && mem.Byte(target + GameAddresses.TARGET_MULTISAMPLED) != 0;

    /// <summary>The depth-stencil view of the post-process manager <paramref name="pm"/>'s scene depth; 0 when none.</summary>
    public static nint DepthView(IGameMemory mem, nint pm) =>
        pm == 0 ? 0 : View(mem, mem.Pointer(pm + GameAddresses.PM_DEPTH), GameAddresses.TARGET_DSV);

    private static nint View(IGameMemory mem, nint target, int field) =>
        target == 0 || mem.Byte(target + GameAddresses.TARGET_KIND) != 0 ? 0 : mem.Pointer(target + field);
}

/// <summary>Whether a packet waits for an AfterPost callback (review r1 S2: decided when it is queued).</summary>
internal static class AfterPostPlan {
    /// <summary>Only when the hook is live, the packet has AfterPost items, and the frame will reach renderBright: in
    ///     menu-capture state 2 the post chain is skipped, so no callback would come and the frame's Overlay would be lost
    ///     (review late N1); the World or late pass draws the AfterPost items instead.</summary>
    public static bool Decide(bool hooked, bool hasItems, uint menuCaptureState) => hooked && hasItems && menuCaptureState != 2;
}
