using Xertrov.Draw3D.Api;
using Xertrov.Draw3D.Frame;
using Xertrov.Draw3D.Interop;
using Xertrov.Draw3D.Shaders;

namespace Xertrov.Draw3D.Render;

/// <summary>Shaders, input layouts and state objects, created once on the render thread's first callback (design 7).
///     State objects are cached per (depth mode, pass), blend mode and cull mode: a handful in total.</summary>
internal sealed unsafe class Pipelines : IDisposable {
    public void* VsLine, VsQuad, VsMesh;
    public void* PsLine, PsQuadColor, PsQuadTex, PsPoint, PsText, PsPlate, PsMeshColor, PsMeshTex, PsMeshLit, PsMeshLitTex;
    public void* LayoutLine, LayoutQuad, LayoutMesh;
    public void* SamplerLinear, SamplerPoint, SamplerWrap, SamplerPointWrap;
    private readonly void*[] _depth = new void*[8];       // (DepthMode, pass) -> state
    private readonly void*[] _blend = new void*[4];       // BlendMode -> state
    private readonly void*[] _raster = new void*[3];      // CullMode -> state

    public static Pipelines Create(Device d) {
        var p = new Pipelines();
        try {
            p.CreateShaders(d);
            p.CreateLayouts(d);
            p.CreateStates(d);
            return p;
        } catch {
            p.Dispose();
            throw;
        }
    }

    private void CreateShaders(Device d) {
        VsLine = d.CreateVertexShader(Dxbc.VsLine, "vs_line");
        VsQuad = d.CreateVertexShader(Dxbc.VsQuad, "vs_quad");
        VsMesh = d.CreateVertexShader(Dxbc.VsMesh, "vs_mesh");
        PsLine = d.CreatePixelShader(Dxbc.PsLine, "ps_line");
        PsQuadColor = d.CreatePixelShader(Dxbc.PsQuadColor, "ps_quad_color");
        PsQuadTex = d.CreatePixelShader(Dxbc.PsQuadTex, "ps_quad_tex");
        PsPoint = d.CreatePixelShader(Dxbc.PsPoint, "ps_point");
        PsText = d.CreatePixelShader(Dxbc.PsText, "ps_text");
        PsPlate = d.CreatePixelShader(Dxbc.PsPlate, "ps_plate");
        PsMeshColor = d.CreatePixelShader(Dxbc.PsMeshColor, "ps_mesh_color");
        PsMeshTex = d.CreatePixelShader(Dxbc.PsMeshTex, "ps_mesh_tex");
        PsMeshLit = d.CreatePixelShader(Dxbc.PsMeshLit, "ps_mesh_lit");
        PsMeshLitTex = d.CreatePixelShader(Dxbc.PsMeshLitTex, "ps_mesh_lit_tex");
    }

    private void CreateLayouts(Device d) {
        LayoutLine = InputLayouts.Line(d);
        LayoutQuad = InputLayouts.Quad(d);
        LayoutMesh = InputLayouts.Mesh(d);
    }

    private void CreateStates(Device d) {
        for (int m = 0; m < 4; m++) {
            _depth[m * 2] = DepthState(d, (DepthMode)m, DepthPass.Normal);
            _depth[m * 2 + 1] = DepthState(d, (DepthMode)m, DepthPass.Hidden);
            _blend[m] = BlendState(d, (BlendMode)m);
        }
        for (int c = 0; c < 3; c++) { _raster[c] = RasterState(d, (CullMode)c); }
        SamplerLinear = Sampler(d, false, false);
        SamplerPoint = Sampler(d, true, false);
        SamplerWrap = Sampler(d, false, true);
        SamplerPointWrap = Sampler(d, true, true);
    }

    public void* Depth(DepthMode mode, DepthPass pass) => _depth[(int)mode * 2 + (int)pass];
    public void* Blend(BlendMode mode) => _blend[(int)mode];
    public void* Raster(CullMode mode) => _raster[(int)mode];

    /// <summary>The pixel shader for an item's stream and shader kind.</summary>
    public void* Pixel(StreamKind stream, ShaderKind shader) => stream switch {
        StreamKind.Lines => PsLine,
        StreamKind.Quads => shader switch {
            ShaderKind.Text => PsText, ShaderKind.Point => PsPoint, ShaderKind.Plate => PsPlate,
            ShaderKind.Textured or ShaderKind.LitTextured => PsQuadTex, _ => PsQuadColor,
        },
        _ => shader switch {
            ShaderKind.Lit => PsMeshLit, ShaderKind.LitTextured => PsMeshLitTex, ShaderKind.Textured => PsMeshTex,
            _ => PsMeshColor,
        },
    };

    /// <summary>Depth states: Test = LESS_EQUAL, no write; TestWrite = LESS_EQUAL, write; XRay normal pass = Test,
    ///     hidden pass = GREATER, no write; Always = no depth test.</summary>
    private static void* DepthState(Device d, DepthMode mode, DepthPass pass) {
        D3D11_DEPTH_STENCIL_DESC desc = default;
        desc.DepthEnable = mode == DepthMode.Always ? 0 : 1;
        desc.DepthWriteMask = mode == DepthMode.TestWrite && pass == DepthPass.Normal ? D3D.DEPTH_WRITE_MASK_ALL : D3D.DEPTH_WRITE_MASK_ZERO;
        desc.DepthFunc = mode == DepthMode.XRay && pass == DepthPass.Hidden ? D3D.COMPARISON_GREATER : D3D.COMPARISON_LESS_EQUAL;
        desc.StencilEnable = 0;
        desc.StencilReadMask = 0xFF;
        desc.StencilWriteMask = 0xFF;
        desc.FrontFace = new D3D11_DEPTH_STENCILOP_DESC { StencilFailOp = D3D.STENCIL_OP_KEEP, StencilDepthFailOp = D3D.STENCIL_OP_KEEP, StencilPassOp = D3D.STENCIL_OP_KEEP, StencilFunc = D3D.COMPARISON_ALWAYS };
        desc.BackFace = desc.FrontFace;
        return d.CreateDepthStencilState(&desc, "depth state");
    }

    /// <summary>Blend states write render target 0 only (RT1..7 write mask 0: the game's normals target, read by HDAO,
    ///     keeps the world's values; design 6).</summary>
    private static void* BlendState(Device d, BlendMode mode) {
        D3D11_BLEND_DESC desc = default;
        desc.IndependentBlendEnable = 1;
        D3D11_RENDER_TARGET_BLEND_DESC rt = mode switch {
            BlendMode.Opaque => new() { BlendEnable = 0, SrcBlend = D3D.BLEND_ONE, DestBlend = D3D.BLEND_ZERO, BlendOp = D3D.BLEND_OP_ADD,
                SrcBlendAlpha = D3D.BLEND_ONE, DestBlendAlpha = D3D.BLEND_ZERO, BlendOpAlpha = D3D.BLEND_OP_ADD },
            BlendMode.Additive => new() { BlendEnable = 1, SrcBlend = D3D.BLEND_SRC_ALPHA, DestBlend = D3D.BLEND_ONE, BlendOp = D3D.BLEND_OP_ADD,
                SrcBlendAlpha = D3D.BLEND_ZERO, DestBlendAlpha = D3D.BLEND_ONE, BlendOpAlpha = D3D.BLEND_OP_ADD },
            BlendMode.Premultiplied => new() { BlendEnable = 1, SrcBlend = D3D.BLEND_ONE, DestBlend = D3D.BLEND_INV_SRC_ALPHA, BlendOp = D3D.BLEND_OP_ADD,
                SrcBlendAlpha = D3D.BLEND_ONE, DestBlendAlpha = D3D.BLEND_INV_SRC_ALPHA, BlendOpAlpha = D3D.BLEND_OP_ADD },
            _ => new() { BlendEnable = 1, SrcBlend = D3D.BLEND_SRC_ALPHA, DestBlend = D3D.BLEND_INV_SRC_ALPHA, BlendOp = D3D.BLEND_OP_ADD,
                SrcBlendAlpha = D3D.BLEND_ZERO, DestBlendAlpha = D3D.BLEND_ONE, BlendOpAlpha = D3D.BLEND_OP_ADD },
        };
        // the destination alpha is kept (the game may use it); only colour changes
        rt.RenderTargetWriteMask = 0x7;
        desc.RenderTarget[0] = rt;
        for (int i = 1; i < D3D.SIMULTANEOUS_RENDER_TARGET_COUNT; i++) { desc.RenderTarget[i] = default; }
        return d.CreateBlendState(&desc, "blend state");
    }

    /// <summary>Front faces are counter-clockwise on screen (outward right-hand-rule triangles; ShapesTests).</summary>
    private static void* RasterState(Device d, CullMode mode) {
        D3D11_RASTERIZER_DESC desc = new() {
            FillMode = D3D.FILL_SOLID,
            CullMode = mode switch { CullMode.Back => D3D.CULL_BACK, CullMode.Front => D3D.CULL_FRONT, _ => D3D.CULL_NONE },
            FrontCounterClockwise = 1, DepthClipEnable = 1, ScissorEnable = 0, MultisampleEnable = 0, AntialiasedLineEnable = 0,
        };
        return d.CreateRasterizerState(&desc, "raster state");
    }

    public void* TextureSampler(TextureOptions options) => options.Wrap
        ? (options.PointFilter ? SamplerPointWrap : SamplerWrap) : (options.PointFilter ? SamplerPoint : SamplerLinear);

    private static void* Sampler(Device d, bool point, bool wrap) {
        uint address = wrap ? D3D.TEXTURE_ADDRESS_WRAP : D3D.TEXTURE_ADDRESS_CLAMP;
        D3D11_SAMPLER_DESC desc = new() {
            Filter = point ? D3D.FILTER_MIN_MAG_MIP_POINT : D3D.FILTER_MIN_MAG_MIP_LINEAR, AddressU = address, AddressV = address,
            AddressW = address, MaxAnisotropy = 1, ComparisonFunc = D3D.COMPARISON_NEVER, MinLOD = 0, MaxLOD = float.MaxValue,
        };
        return d.CreateSamplerState(&desc, "sampler");
    }

    public void Dispose() {
        Com.Clear(ref VsLine); Com.Clear(ref VsQuad); Com.Clear(ref VsMesh);
        Com.Clear(ref PsLine); Com.Clear(ref PsQuadColor); Com.Clear(ref PsQuadTex); Com.Clear(ref PsPoint);
        Com.Clear(ref PsText); Com.Clear(ref PsPlate); Com.Clear(ref PsMeshColor); Com.Clear(ref PsMeshTex);
        Com.Clear(ref PsMeshLit); Com.Clear(ref PsMeshLitTex);
        Com.Clear(ref LayoutLine); Com.Clear(ref LayoutQuad); Com.Clear(ref LayoutMesh);
        Com.Clear(ref SamplerLinear); Com.Clear(ref SamplerPoint); Com.Clear(ref SamplerWrap); Com.Clear(ref SamplerPointWrap);
        for (int i = 0; i < _depth.Length; i++) { Com.Release(_depth[i]); _depth[i] = null; }
        for (int i = 0; i < _blend.Length; i++) { Com.Release(_blend[i]); _blend[i] = null; }
        for (int i = 0; i < _raster.Length; i++) { Com.Release(_raster[i]); _raster[i] = null; }
    }
}
