using Xertrov.Draw3D.Interop;
using Xertrov.Draw3D.Shaders;

namespace Xertrov.Draw3D.Render;

/// <summary>Input layouts matching <c>LineVert</c>, <c>QuadVert</c> and <c>MeshVert</c> (Geometry/VertexFormats.Pure.cs)
///     and the HLSL input structs; the offsets are pinned by <see cref="VertexLayouts"/> and its tests.</summary>
internal static unsafe class InputLayouts {
    private static readonly byte[] POSITION = "POSITION\0"u8.ToArray(), TEXCOORD = "TEXCOORD\0"u8.ToArray(),
                                   COLOR = "COLOR\0"u8.ToArray(), NORMAL = "NORMAL\0"u8.ToArray();

    private static D3D11_INPUT_ELEMENT_DESC E(byte* name, uint index, uint format, uint offset) => new() {
        SemanticName = name, SemanticIndex = index, Format = format, InputSlot = 0, AlignedByteOffset = offset,
        InputSlotClass = D3D.INPUT_PER_VERTEX_DATA, InstanceDataStepRate = 0,
    };

    public static void* Line(Device d) {
        fixed (byte* pos = POSITION, tex = TEXCOORD, col = COLOR) {
            D3D11_INPUT_ELEMENT_DESC* e = stackalloc D3D11_INPUT_ELEMENT_DESC[8];
            e[0] = E(pos, 0, D3D.FORMAT_R32G32B32_FLOAT, VertexLayouts.LINE_P);
            e[1] = E(pos, 1, D3D.FORMAT_R32G32B32_FLOAT, VertexLayouts.LINE_OTHER);
            e[2] = E(tex, 0, D3D.FORMAT_R32_FLOAT, VertexLayouts.LINE_SIDE);
            e[3] = E(tex, 1, D3D.FORMAT_R32_FLOAT, VertexLayouts.LINE_WIDTH);
            e[4] = E(col, 0, D3D.FORMAT_R8G8B8A8_UNORM, VertexLayouts.LINE_RGBA);
            e[5] = E(tex, 2, D3D.FORMAT_R32_FLOAT, VertexLayouts.LINE_BIAS);
            e[6] = E(tex, 3, D3D.FORMAT_R32_FLOAT, VertexLayouts.LINE_ANCHOR);
            e[7] = E(tex, 4, D3D.FORMAT_R32G32_FLOAT, VertexLayouts.LINE_DASH);
            return d.CreateInputLayout(e, 8, Dxbc.VsLine, "line layout");
        }
    }

    public static void* Quad(Device d) {
        fixed (byte* pos = POSITION, tex = TEXCOORD, col = COLOR) {
            D3D11_INPUT_ELEMENT_DESC* e = stackalloc D3D11_INPUT_ELEMENT_DESC[7];
            e[0] = E(pos, 0, D3D.FORMAT_R32G32B32_FLOAT, VertexLayouts.QUAD_CENTRE);
            e[1] = E(tex, 0, D3D.FORMAT_R32G32_FLOAT, VertexLayouts.QUAD_OFFSET);
            e[2] = E(tex, 1, D3D.FORMAT_R32G32_FLOAT, VertexLayouts.QUAD_UV);
            e[3] = E(col, 0, D3D.FORMAT_R8G8B8A8_UNORM, VertexLayouts.QUAD_RGBA);
            e[4] = E(tex, 2, D3D.FORMAT_R32_FLOAT, VertexLayouts.QUAD_BIAS);
            e[5] = E(tex, 3, D3D.FORMAT_R32_FLOAT, VertexLayouts.QUAD_ANCHOR);
            e[6] = E(tex, 4, D3D.FORMAT_R32_FLOAT, VertexLayouts.QUAD_MODE);
            return d.CreateInputLayout(e, 7, Dxbc.VsQuad, "quad layout");
        }
    }

    public static void* Mesh(Device d) {
        fixed (byte* pos = POSITION, nrm = NORMAL, tex = TEXCOORD, col = COLOR) {
            D3D11_INPUT_ELEMENT_DESC* e = stackalloc D3D11_INPUT_ELEMENT_DESC[6];
            e[0] = E(pos, 0, D3D.FORMAT_R32G32B32_FLOAT, VertexLayouts.MESH_P);
            e[1] = E(nrm, 0, D3D.FORMAT_R32G32B32_FLOAT, VertexLayouts.MESH_N);
            e[2] = E(tex, 0, D3D.FORMAT_R32G32_FLOAT, VertexLayouts.MESH_UV);
            e[3] = E(col, 0, D3D.FORMAT_R8G8B8A8_UNORM, VertexLayouts.MESH_RGBA);
            e[4] = E(tex, 1, D3D.FORMAT_R32_FLOAT, VertexLayouts.MESH_ANCHOR);
            e[5] = E(tex, 2, D3D.FORMAT_R32_FLOAT, VertexLayouts.MESH_BIAS);
            return d.CreateInputLayout(e, 6, Dxbc.VsMesh, "mesh layout");
        }
    }
}
