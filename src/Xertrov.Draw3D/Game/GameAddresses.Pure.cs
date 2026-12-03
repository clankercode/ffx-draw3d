namespace Xertrov.Draw3D.Game;

/// <summary>FFX.exe (Steam build 25501027) addresses draw3d reads or calls, as Fahrenheit offsets (VA − 0x400000).
///     Sources and confidence: ff33 <c>research/ffx/2026-12-03-draw3d-injection.md</c> (V = verified live or in
///     Ghidra), <c>2026-11-22-player-position-and-minimap.md</c>, <c>2026-12-03-draw3d-anchors.md</c>,
///     Fahrenheit alpha12 <c>src/core/ffx/gstate.cs</c>.</summary>
internal static class GameAddresses {
    /// <summary>0x006429f0 <c>graphicRegisterDelegation</c> cdecl(data*, size, flags, fn) → record (V, M1 live).</summary>
    public const nint REGISTER_DELEGATION = 0x2429F0;
    /// <summary>0x00ccca98 <c>g_RenderDelegationHelper</c>* {count | flag, records*} (V).</summary>
    public const nint G_DELEGATION_HELPER = 0x8CCA98;
    /// <summary>0x00cccaa0 HANDLE of the delegation mutex (V).</summary>
    public const nint G_DELEGATION_MUTEX = 0x8CCAA0;
    /// <summary>0x005b5880 <c>PRenderCommandQueue_queueCallback</c> thiscall(renderer; fn, data) → 0 ok (V, M1 live).</summary>
    public const nint QUEUE_CALLBACK = 0x1B5880;

    /// <summary><c>PRenderer_beginScene</c> 0x005b5e30, thiscall(renderer; flags) ret 4: queues command 0x13 (bind the
    ///     selected targets; flags = clear, 0 = none); <c>PRenderer_endScene</c> 0x005b6950, thiscall(renderer; flags)
    ///     ret 4: queues command 0x15 (resolve). Both return 0 on success (V, decompile).</summary>
    public const nint BEGIN_SCENE = 0x1B5E30, END_SCENE = 0x1B6950;

    /// <summary><c>PhyreScene_isGlowAfterVFX</c> 0x0065efa0, fastcall(scene) → AL; first call in a frame at 0x0066983d,
    ///     the join after the <c>postTransparent</c> water pass (run or skipped), before glow (V; ff33 research
    ///     2026-12-03-draw3d-late-draw.md). draw3d's World late hook.</summary>
    public const nint IS_GLOW_AFTER_VFX = 0x25EFA0;
    /// <summary><c>g_MenuCaptureState</c> 0x01340844 (u32): 2 while the game captures the scene for a menu background;
    ///     <c>PhyreScene_render</c> then skips the post chain, renderBright included (JZ at 0x00669f67), but not the world
    ///     delegation or the late join. Written only at 0x00668e04 and 0x0066ae6f (both = 2), never between the 0x4000
    ///     delegation and that test (review late N1; xrefs).</summary>
    public const nint G_MENU_CAPTURE_STATE = 0xF40844;
    /// <summary>The renderer's flags word (+4): bit 0 = in a scene (<c>beginScene</c> 0x005b5e30 sets it before it
    ///     allocates its command and returns 0xd with it still set when the ring is full; <c>endScene</c> clears it).</summary>
    public const int RENDERER_FLAGS = 0x4;
    /// <summary>0x00ccb9d8 <c>g_PhyreScene</c>: +0xd0 renderer, +0xdc main camera (V).</summary>
    public const nint G_PHYRE_SCENE = 0x8CB9D8;
    public const int SCENE_RENDERER = 0xD0, SCENE_CAMERA = 0xDC;
    /// <summary>0x00ccb9c0 byte <c>g_PhyreScene3D</c>: 1 = real-time 3D scene, 0 = pre-rendered 2D room (V).</summary>
    public const nint G_SCENE_3D = 0x8CB9C0;
    /// <summary>0x0112a8e0 i8 <c>g_BtlStatus</c>: 0 field, 1/2 fight running (summons and overdrives included),
    ///     3..0x16 loading, 0x17..0x21 ending (V, MsBattleProcess_Status 0x007917d0; ff33 control BattlePhase.Pure.cs).</summary>
    public const nint G_BTL_STATUS = 0xD2A8E0;
    /// <summary>0x01300788 u32 <c>g_PlayerActor</c> (<c>Sg_GetPlayer</c> 0x0082d860 returns it) (V).</summary>
    public const nint G_PLAYER_ACTOR = 0xF00788;
    /// <summary>0x023c44e4 Actor* <c>g_ChrArray</c>, the one character array (field actors, spawned actors and battle
    ///     actors), 0x880 bytes each (Fahrenheit <c>Globals.actors</c> offset 0x1FC44E4; fps-unlock Game.cs) (source).</summary>
    public const nint G_ACTORS = 0x1FC44E4;
    /// <summary>0x023c44e0 i32 <c>g_ChrCount</c>: the array's slot count (fps-unlock Game.cs) (source).</summary>
    public const nint G_ACTOR_COUNT = 0x1FC44E0;
    /// <summary>Upper bound on <see cref="G_ACTOR_COUNT"/> before it is trusted (rooms have up to a few dozen).</summary>
    public const int ACTOR_COUNT_MAX = 1024;
    public const int ACTOR_SIZE = 0x880, ACTOR_POS = 0x0C;
    /// <summary>Actor +0x1d0: the root matrix <c>Ch_DrawMain</c> draws the model with (row vectors, model mm → game
    ///     units, scale 0.001); its row 3 (+0x200) is the root position in game space (live, instance 27: equals +0x0C,
    ///     w = 1) (V). fps-unlock does NOT write it between ticks: it keeps it as the truth and corrects the instance's
    ///     world matrix at draw time (FrameHooks.Corrections, delta = truth⁻¹ × drawn), so this steps at the tick rate;
    ///     anchors read the drawn instance first (<see cref="ACTOR_INSTANCES"/>).</summary>
    public const int ACTOR_ROOT_MATRIX = 0x1D0, ACTOR_DRAWN_POS = 0x200, ACTOR_DRAWN_W = 0x20C;
    /// <summary>Actor +2: nonzero while the slot is in use (<c>Ch_Allocate</c> sets it) (source).</summary>
    public const int ACTOR_IN_USE = 0x2;
    /// <summary>Actor +0x830: the primary instance list Ch_DrawMain fills (graphicCharacterInstanceSetWorldMatrix
    ///     0x0063c3e0): u32 count (bit 31 a flag) at +0, mesh pointer array at +4. Each mesh's +4 points at its world
    ///     block, a 3x4 matrix of three axis columns then the translation: floats 8..10 (+0x20) = (-x, y, z) in game
    ///     space. Under fps-unlock this is the interpolated, drawn position (it trails the root by half a step at 60 fps
    ///     walking; at rest all agree). (V live: instance 27, room 123, 2026-12-03; corrects the static +0x0c/+0x1c/+0x2c
    ///     in research/ffx/2026-12-03-draw3d-anchors.md section 7.)</summary>
    public const int ACTOR_INSTANCES = 0x830, MESH_WORLD = 0x4, WORLD_TRANSLATION = 0x20;
    /// <summary>How far the drawn instance may be from the root and still count as the root's mesh. Interpolation lag
    ///     is along the walk (under one tick of movement, about 5 units walking at 60 fps, more on a chocobo) and
    ///     rarely vertical; a mixed rig's first mesh can be a model part (a head, a hat: research section 7, the
    ///     ByMdlID path), offset mostly upwards. Beyond either bound the root is used (a jump or fall then steps at
    ///     the tick rate).</summary>
    public const float DRAWN_MAX_OFFSET = 32f, DRAWN_MAX_DY = 4f;
    /// <summary>Instance lists longer than this are not trusted.</summary>
    public const int INSTANCE_COUNT_MAX = 256;
    /// <summary>0x011334d4 Chr* battle actors (<c>g_BtlChrTop</c>, Fahrenheit <c>player_characters</c>): 31 × 0xF90;
    ///     party/aeons 0..0x13, enemies 0x14..0x1B; <c>in_battle</c> +0xDC8; <c>Chr.actor</c> +0 (V static,
    ///     ff33-chief battleanchor findings 2026-12-03).</summary>
    public const nint G_BTL_CHR_TOP = 0xD334D4;
    public const int CHR_SIZE = 0xF90, CHR_COUNT = 31, CHR_ACTOR = 0x0, CHR_IN_BATTLE = 0xDC8;
    public const int BTL_PARTY_FIRST = 0, BTL_PARTY_COUNT = 0x14, BTL_ENEMY_FIRST = 0x14, BTL_ENEMY_COUNT = 8;

    /// <summary>Camera fields (V): +0x74 view-projection (render space, OpenGL clip), +0xb8 near, +0xbc far, +0x150
    ///     aspect, +0x154 vertical fov (radians).</summary>
    public const int CAM_VP = 0x74, CAM_NEAR = 0xB8, CAM_FAR = 0xBC, CAM_ASPECT = 0x150, CAM_FOV = 0x154;

    /// <summary><c>g_RenderInterface</c> fields (V, M1 live): device +0x6c, immediate context +0x70, target size
    ///     +0x1334/+0x1338.</summary>
    public const int RI_DEVICE = 0x6C, RI_CONTEXT = 0x70, RI_TARGET_W = 0x1334, RI_TARGET_H = 0x1338;

    /// <summary>0x00c34154 f32: the output aspect <c>setNon16By9Viewport</c> 0x00698750 letterboxes to (review round 2).</summary>
    public const nint G_OUTPUT_ASPECT = 0x834154;

    /// <summary>Delegation flag for the world layer: after <c>Draw3DWorld</c>, before <c>endScene</c> (V, M1).</summary>
    public const uint FLAG_WORLD = 0x4000;

    /// <summary><c>PostProcessManager_renderBright</c> 0x00695440, thiscall(pm; renderer, target) ret 8, the last post
    ///     pass; its single caller 0x0066a704 runs in every frame the world delegation runs (ff33 research section 8,
    ///     V). draw3d's AfterPost hook calls it, then queues the AfterPost callback.</summary>
    public const nint RENDER_BRIGHT = 0x295440;

    /// <summary>Scene +0x10cc: the post-process manager; pm +0x8c the scene colour surface (the finished picture after
    ///     <c>renderBright</c>), pm +0x90 the scene depth surface (V, research sections 2 and 8).</summary>
    public const int SCENE_PM = 0x10CC, PM_COLOR = 0x8C, PM_DEPTH = 0x90;

    /// <summary>A Phyre render target (pm+0x8c, pm+0x90): byte +4 its kind (0 = 2D, 1 volume, 2 cube), +0x10 the
    ///     render target view, +0x14 the depth-stencil view, both made on first bind (<c>createViews</c> 0x00591460,
    ///     <c>bindRenderTargets</c> 0x0058c830; V, research section 8).</summary>
    public const int TARGET_KIND = 0x4, TARGET_RTV = 0x10, TARGET_DSV = 0x14;

    /// <summary>Render target byte +5: multisampled (the views are TEXTURE2DMS; <c>createViews</c> 0x00591460; V).</summary>
    public const int TARGET_MULTISAMPLED = 0x5;
}
