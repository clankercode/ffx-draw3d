using System.Numerics;

namespace Xertrov.Draw3D.Maths;

/// <summary>The game's own projection, re-implemented to test draw3d's maths against it.</summary>
internal static class GameProjection {
    /// <summary><c>graphicFontGetScreenWH</c> 0x00640db0: the virtual screen the game projects onto.</summary>
    public const float SCREEN_W = 1920f, SCREEN_H = 1080f;

    /// <summary><c>PhyreScene_Project3DPointOntoScreen</c> 0x006526a0, 3D branch (mode 0 or 1 in a 3D scene), before
    ///     its integer truncation: the row vector (-x, -y, z, 1) times camera +0x74; x and y divided by w and negated
    ///     when w is negative (0x0065281c); screen = (960 ndc_x, -540 ndc_y), centred, y down (0x0065287c..0x006528af;
    ///     the 0.5 is the double at 0x00b92220). Returns the centred position and 1/w (the function's ST0 result).</summary>
    public static Vector2 Project3D(Matrix4x4 cameraVp, Vector3 game, out float invW) {
        Vector4 c = Vector4.Transform(new Vector4(-game.X, -game.Y, game.Z, 1f), cameraVp);
        float nx = c.X / c.W, ny = c.Y / c.W;
        if (c.W < 0) { nx = -nx; ny = -ny; }
        invW = 1f / c.W;
        return new Vector2(SCREEN_W * nx * 0.5f, -(SCREEN_H * ny) * 0.5f);
    }

    /// <summary>The 2D-room branch of the same function (<c>g_PhyreScene3D == 0</c>, mode != 0): the view-projection is
    ///     <c>GetScreenAdjustedView</c> (0x00651650) times the inverse of the main camera's +0xb4 matrix (a 3x4,
    ///     identity when null). In System.Numerics row-vector order the inverse applies first. Confidence: inferred
    ///     from the decompile; checked live in a 2D room (plan task 12).</summary>
    public static Matrix4x4 Vp2D(Matrix4x4 screenAdjustedView, Matrix4x4 cameraB4) =>
        Matrix4x4.Invert(cameraB4, out Matrix4x4 inv) ? inv * screenAdjustedView : screenAdjustedView;
}
