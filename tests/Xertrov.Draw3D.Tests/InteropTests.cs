using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Xertrov.Draw3D.Frame;
using Xertrov.Draw3D.Geometry;
using Xertrov.Draw3D.Interop;
using Xertrov.Draw3D.Render;
using Xunit;

namespace Xertrov.Draw3D.Tests;

public class InteropTests {
    /// <summary>The vtable order from the Windows SDK headers (mingw-w64 d3d11.h / d3d11_1.h, IDL-generated). Every
    ///     slot draw3d calls is listed here by hand; a change to <see cref="Slots"/> must match this table.</summary>
    private static readonly Dictionary<string, string[]> SdkOrder = new() {
        ["IWICImagingFactory"] = ["QueryInterface", "AddRef", "Release", "CreateDecoderFromFilename", "CreateDecoderFromStream",
            "CreateDecoderFromFileHandle", "CreateComponentInfo", "CreateDecoder", "CreateEncoder", "CreatePalette", "CreateFormatConverter"],
        ["IWICBitmapDecoder"] = ["QueryInterface", "AddRef", "Release", "QueryCapability", "Initialize", "GetContainerFormat",
            "GetDecoderInfo", "CopyPalette", "GetMetadataQueryReader", "GetPreview", "GetColorContexts", "GetThumbnail", "GetFrameCount", "GetFrame"],
        ["IWICFormatConverter"] = ["QueryInterface", "AddRef", "Release", "GetSize", "GetPixelFormat", "GetResolution", "CopyPalette", "CopyPixels", "Initialize"],
        ["IUnknown"] = ["QueryInterface", "AddRef", "Release"],
        ["ID3D11DeviceChild"] = ["QueryInterface", "AddRef", "Release", "GetDevice", "GetPrivateData", "SetPrivateData", "SetPrivateDataInterface"],
        ["ID3D11View"] = ["QueryInterface", "AddRef", "Release", "GetDevice", "GetPrivateData", "SetPrivateData", "SetPrivateDataInterface", "GetResource"],
        ["ID3D11Texture2D"] = ["QueryInterface", "AddRef", "Release", "GetDevice", "GetPrivateData", "SetPrivateData", "SetPrivateDataInterface",
                               "GetType", "SetEvictionPriority", "GetEvictionPriority", "GetDesc"],
        ["ID3D11Device"] = ["QueryInterface", "AddRef", "Release", "CreateBuffer", "CreateTexture1D", "CreateTexture2D", "CreateTexture3D",
            "CreateShaderResourceView", "CreateUnorderedAccessView", "CreateRenderTargetView", "CreateDepthStencilView", "CreateInputLayout",
            "CreateVertexShader", "CreateGeometryShader", "CreateGeometryShaderWithStreamOutput", "CreatePixelShader", "CreateHullShader",
            "CreateDomainShader", "CreateComputeShader", "CreateClassLinkage", "CreateBlendState", "CreateDepthStencilState",
            "CreateRasterizerState", "CreateSamplerState", "CreateQuery", "CreatePredicate", "CreateCounter", "CreateDeferredContext",
            "OpenSharedResource", "CheckFormatSupport", "CheckMultisampleQualityLevels", "CheckCounterInfo", "CheckCounter",
            "CheckFeatureSupport", "GetPrivateData", "SetPrivateData", "SetPrivateDataInterface", "GetFeatureLevel", "GetCreationFlags",
            "GetDeviceRemovedReason", "GetImmediateContext", "SetExceptionMode", "GetExceptionMode"],
        ["ID3D11DeviceContext"] = ["QueryInterface", "AddRef", "Release", "GetDevice", "GetPrivateData", "SetPrivateData",
            "SetPrivateDataInterface", "VSSetConstantBuffers", "PSSetShaderResources", "PSSetShader", "PSSetSamplers", "VSSetShader",
            "DrawIndexed", "Draw", "Map", "Unmap", "PSSetConstantBuffers", "IASetInputLayout", "IASetVertexBuffers", "IASetIndexBuffer",
            "DrawIndexedInstanced", "DrawInstanced", "GSSetConstantBuffers", "GSSetShader", "IASetPrimitiveTopology",
            "VSSetShaderResources", "VSSetSamplers", "Begin", "End", "GetData", "SetPredication", "GSSetShaderResources", "GSSetSamplers",
            "OMSetRenderTargets", "OMSetRenderTargetsAndUnorderedAccessViews", "OMSetBlendState", "OMSetDepthStencilState",
            "SOSetTargets", "DrawAuto", "DrawIndexedInstancedIndirect", "DrawInstancedIndirect", "Dispatch", "DispatchIndirect",
            "RSSetState", "RSSetViewports", "RSSetScissorRects", "CopySubresourceRegion", "CopyResource", "UpdateSubresource",
            "CopyStructureCount", "ClearRenderTargetView", "ClearUnorderedAccessViewUint", "ClearUnorderedAccessViewFloat",
            "ClearDepthStencilView", "GenerateMips", "SetResourceMinLOD", "GetResourceMinLOD", "ResolveSubresource",
            "ExecuteCommandList", "HSSetShaderResources", "HSSetShader", "HSSetSamplers", "HSSetConstantBuffers",
            "DSSetShaderResources", "DSSetShader", "DSSetSamplers", "DSSetConstantBuffers", "CSSetShaderResources",
            "CSSetUnorderedAccessViews", "CSSetShader", "CSSetSamplers", "CSSetConstantBuffers", "VSGetConstantBuffers",
            "PSGetShaderResources", "PSGetShader", "PSGetSamplers", "VSGetShader", "PSGetConstantBuffers", "IAGetInputLayout",
            "IAGetVertexBuffers", "IAGetIndexBuffer", "GSGetConstantBuffers", "GSGetShader", "IAGetPrimitiveTopology",
            "VSGetShaderResources", "VSGetSamplers", "GetPredication", "GSGetShaderResources", "GSGetSamplers", "OMGetRenderTargets",
            "OMGetRenderTargetsAndUnorderedAccessViews", "OMGetBlendState", "OMGetDepthStencilState", "SOGetTargets", "RSGetState",
            "RSGetViewports", "RSGetScissorRects", "HSGetShaderResources", "HSGetShader", "HSGetSamplers", "HSGetConstantBuffers",
            "DSGetShaderResources", "DSGetShader", "DSGetSamplers", "DSGetConstantBuffers", "CSGetShaderResources",
            "CSGetUnorderedAccessViews", "CSGetShader", "CSGetSamplers", "CSGetConstantBuffers", "ClearState", "Flush", "GetType",
            "GetContextFlags", "FinishCommandList"],
    };

    [Fact]
    public void slots_match_sdk_order() {
        foreach ((string iface, string method, int slot) in Slots.All) {
            Assert.True(SdkOrder.ContainsKey(iface), iface);
            string[] order = SdkOrder[iface];
            Assert.True(slot < order.Length, $"{iface}.{method} slot {slot} past the vtable");
            Assert.Equal($"{iface}.{method}", $"{iface}.{order[slot]}");
        }
    }

    [Fact]
    public void vertex_offsets_match_the_structs() {
        void Check<T>(string field, uint offset) => Assert.Equal((nint)offset, Marshal.OffsetOf<T>(field));
        Check<LineVert>("P", VertexLayouts.LINE_P);
        Check<LineVert>("Other", VertexLayouts.LINE_OTHER);
        Check<LineVert>("Side", VertexLayouts.LINE_SIDE);
        Check<LineVert>("Width", VertexLayouts.LINE_WIDTH);
        Check<LineVert>("Rgba", VertexLayouts.LINE_RGBA);
        Check<LineVert>("DepthBias", VertexLayouts.LINE_BIAS);
        Check<LineVert>("Anchor", VertexLayouts.LINE_ANCHOR);
        Check<LineVert>("Dash", VertexLayouts.LINE_DASH);
        Check<QuadVert>("Centre", VertexLayouts.QUAD_CENTRE);
        Check<QuadVert>("Offset", VertexLayouts.QUAD_OFFSET);
        Check<QuadVert>("Uv", VertexLayouts.QUAD_UV);
        Check<QuadVert>("Rgba", VertexLayouts.QUAD_RGBA);
        Check<QuadVert>("DepthBias", VertexLayouts.QUAD_BIAS);
        Check<QuadVert>("Anchor", VertexLayouts.QUAD_ANCHOR);
        Check<QuadVert>("Mode", VertexLayouts.QUAD_MODE);
        Check<MeshVert>("P", VertexLayouts.MESH_P);
        Check<MeshVert>("N", VertexLayouts.MESH_N);
        Check<MeshVert>("Uv", VertexLayouts.MESH_UV);
        Check<MeshVert>("Rgba", VertexLayouts.MESH_RGBA);
        Check<MeshVert>("Anchor", VertexLayouts.MESH_ANCHOR);
        Check<MeshVert>("DepthBias", VertexLayouts.MESH_BIAS);
        Assert.Equal(LineVert.SIZE, Marshal.SizeOf<LineVert>());
        Assert.Equal(QuadVert.SIZE, Marshal.SizeOf<QuadVert>());
        Assert.Equal(MeshVert.SIZE, Marshal.SizeOf<MeshVert>());
    }

    [Fact]
    public void constant_buffers_are_16_byte_multiples_matching_the_hlsl() {
        Assert.Equal(FrameConstants.SIZE, Marshal.SizeOf<FrameConstants>());
        Assert.Equal(ItemConstants.SIZE, Marshal.SizeOf<ItemConstants>());
        Assert.Equal(0, FrameConstants.SIZE % 16);
        Assert.Equal(0, ItemConstants.SIZE % 16);
        Assert.Equal(Recorder.MAX_ANCHORS, AnchorConstants.COUNT);
        // the HLSL's cbuffer Frame: float4x4 (64) + 2 float2 (16) + 4 floats (16) + float3 + pad (16)
        string hlsl = File.ReadAllText(Path.Combine(Repo.Src, "Shaders", "draw3d.hlsl"));
        Assert.Contains("float4 AnchorPos[256];", hlsl);
        Assert.Contains("float  FocalY;", hlsl);
        // cbuffer Item: float4x4 (64) + Tint, Outline (32) + Pulse + Plane (16) + Extra, Accent, Shape (48)
        Assert.Equal(160, ItemConstants.SIZE);
        Assert.Contains("float4 Shape;", hlsl);
    }

    [Fact]
    public void d3d_struct_sizes_match_the_headers() {
        Assert.Equal(24, Marshal.SizeOf<D3D11_BUFFER_DESC>());
        Assert.Equal(32, Marshal.SizeOf<D3D11_RENDER_TARGET_BLEND_DESC>());   // 7 × 4 + 1 byte, padded to 4
        Assert.Equal(8 + 8 * 32, Marshal.SizeOf<D3D11_BLEND_DESC>());
        Assert.Equal(52, Marshal.SizeOf<D3D11_DEPTH_STENCIL_DESC>());
        Assert.Equal(40, Marshal.SizeOf<D3D11_RASTERIZER_DESC>());
        Assert.Equal(52, Marshal.SizeOf<D3D11_SAMPLER_DESC>());
        Assert.Equal(24, Marshal.SizeOf<D3D11_VIEWPORT>());
        Assert.Equal(16, Marshal.SizeOf<D3D11_RECT>());
        Assert.Equal(44, Marshal.SizeOf<D3D11_TEXTURE2D_DESC>());
        Assert.Equal(24, Marshal.SizeOf<D3D11_SHADER_RESOURCE_VIEW_DESC>());
        Assert.Equal(56, Marshal.SizeOf<D3D11_FEATURE_DATA_D3D11_OPTIONS>());
    }

    [Fact]
    public void shader_hashes_match_sources() {
        string path = Path.Combine(Repo.Src, "Shaders", "draw3d.hlsl");
        string sha = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
        Assert.True(sha == Shaders.Dxbc.SOURCE_SHA256, "draw3d.hlsl changed: run scripts/build-shaders.sh");
    }

    [Fact]
    public void every_shader_is_dxbc() {
        foreach (byte[] code in new[] { Shaders.Dxbc.VsLine.ToArray(), Shaders.Dxbc.PsText.ToArray(), Shaders.Dxbc.VsMesh.ToArray() }) {
            Assert.Equal("DXBC"u8.ToArray(), code[..4]);
        }
    }
}
