using System.Runtime.InteropServices;

namespace Xertrov.Draw3D.Interop;

// D3D11 descriptor structs and constants draw3d uses, laid out as d3d11.h declares them (32-bit process: pointers
// are 4 bytes; InteropLayoutTests pins the sizes that do not depend on pointer size). No fh.dll or CsWin32 type.

internal static class D3D {
    public const int S_OK = 0;

    // DXGI_FORMAT
    public const uint FORMAT_UNKNOWN = 0, FORMAT_R32G32B32A32_FLOAT = 2, FORMAT_R32G32B32_FLOAT = 6, FORMAT_R32G32_FLOAT = 16,
        FORMAT_R8G8B8A8_UNORM = 28, FORMAT_R16_UINT = 57, FORMAT_R32_FLOAT = 41, FORMAT_R32_UINT = 42, FORMAT_R8_UNORM = 61,
        FORMAT_D24_UNORM_S8_UINT = 45, FORMAT_R24G8_TYPELESS = 44, FORMAT_R24_UNORM_X8_TYPELESS = 46;

    // D3D11_USAGE
    public const uint USAGE_DEFAULT = 0, USAGE_IMMUTABLE = 1, USAGE_DYNAMIC = 2, USAGE_STAGING = 3;
    // D3D11_BIND_FLAG
    public const uint BIND_VERTEX_BUFFER = 0x1, BIND_INDEX_BUFFER = 0x2, BIND_CONSTANT_BUFFER = 0x4, BIND_SHADER_RESOURCE = 0x8;
    // D3D11_CPU_ACCESS_FLAG
    public const uint CPU_ACCESS_WRITE = 0x10000, CPU_ACCESS_READ = 0x20000;
    // D3D11_MAP
    public const uint MAP_READ = 1, MAP_WRITE_DISCARD = 4, MAP_WRITE_NO_OVERWRITE = 5;
    // D3D11_MAP_FLAG, D3D11_ASYNC_GETDATA_FLAG
    public const uint MAP_FLAG_DO_NOT_WAIT = 0x100000, ASYNC_GETDATA_DONOTFLUSH = 0x1;
    // DXGI_ERROR_WAS_STILL_DRAWING (Map with DO_NOT_WAIT on a resource the GPU still uses)
    public const int DXGI_ERROR_WAS_STILL_DRAWING = unchecked((int)0x887A000A);
    // D3D11_PRIMITIVE_TOPOLOGY
    public const uint TOPOLOGY_TRIANGLELIST = 4;
    // D3D11_INPUT_CLASSIFICATION
    public const uint INPUT_PER_VERTEX_DATA = 0;
    public const uint APPEND_ALIGNED_ELEMENT = 0xFFFFFFFF;

    // D3D11_BLEND
    public const uint BLEND_ZERO = 1, BLEND_ONE = 2, BLEND_SRC_ALPHA = 5, BLEND_INV_SRC_ALPHA = 6;
    // D3D11_BLEND_OP
    public const uint BLEND_OP_ADD = 1;
    public const byte COLOR_WRITE_ENABLE_ALL = 0xF;

    // D3D11_COMPARISON_FUNC
    public const uint COMPARISON_NEVER = 1, COMPARISON_LESS = 2, COMPARISON_EQUAL = 3, COMPARISON_LESS_EQUAL = 4,
        COMPARISON_GREATER = 5, COMPARISON_NOT_EQUAL = 6, COMPARISON_GREATER_EQUAL = 7, COMPARISON_ALWAYS = 8;
    // D3D11_DEPTH_WRITE_MASK
    public const uint DEPTH_WRITE_MASK_ZERO = 0, DEPTH_WRITE_MASK_ALL = 1;
    // D3D11_STENCIL_OP
    public const uint STENCIL_OP_KEEP = 1;

    // D3D11_FILL_MODE, D3D11_CULL_MODE
    public const uint FILL_SOLID = 3;
    public const uint CULL_NONE = 1, CULL_FRONT = 2, CULL_BACK = 3;

    // D3D11_FILTER, D3D11_TEXTURE_ADDRESS_MODE
    public const uint FILTER_MIN_MAG_MIP_LINEAR = 0x15, FILTER_MIN_MAG_MIP_POINT = 0;
    public const uint TEXTURE_ADDRESS_WRAP = 1, TEXTURE_ADDRESS_CLAMP = 3;

    // D3D11_QUERY
    public const uint QUERY_EVENT = 0, QUERY_OCCLUSION = 1, QUERY_TIMESTAMP = 2, QUERY_TIMESTAMP_DISJOINT = 3;

    // D3D11_FEATURE
    public const uint FEATURE_D3D11_OPTIONS = 5;

    // D3D11_SRV_DIMENSION
    public const uint SRV_DIMENSION_TEXTURE2D = 4;

    // counts (d3d11.h)
    public const int SIMULTANEOUS_RENDER_TARGET_COUNT = 8;
    public const int VIEWPORT_AND_SCISSORRECT_OBJECT_COUNT_PER_PIPELINE = 16;

    // IIDs
    public static readonly Guid IID_ID3D11DeviceContext1 = new(0xbb2c6faa, 0xb5fb, 0x4082, 0x8e, 0x6b, 0x38, 0x8b, 0x8c, 0xfa, 0x90, 0xe1);
    public static readonly Guid IID_ID3D11Texture2D = new(0x6f15aaf2, 0xd208, 0x4e89, 0x9a, 0xb4, 0x48, 0x95, 0x35, 0xd3, 0x4f, 0x9c);
}

[StructLayout(LayoutKind.Sequential)]
internal struct D3D11_BUFFER_DESC {
    public uint ByteWidth, Usage, BindFlags, CPUAccessFlags, MiscFlags, StructureByteStride;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct D3D11_SUBRESOURCE_DATA {
    public void* pSysMem;
    public uint SysMemPitch, SysMemSlicePitch;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct D3D11_MAPPED_SUBRESOURCE {
    public void* pData;
    public uint RowPitch, DepthPitch;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct D3D11_INPUT_ELEMENT_DESC {
    public byte* SemanticName;
    public uint SemanticIndex, Format, InputSlot, AlignedByteOffset, InputSlotClass, InstanceDataStepRate;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D3D11_RENDER_TARGET_BLEND_DESC {
    public int BlendEnable;
    public uint SrcBlend, DestBlend, BlendOp, SrcBlendAlpha, DestBlendAlpha, BlendOpAlpha;
    public byte RenderTargetWriteMask;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D3D11_BLEND_DESC {
    public int AlphaToCoverageEnable, IndependentBlendEnable;
    public RenderTargets RenderTarget;

    [System.Runtime.CompilerServices.InlineArray(8)]
    internal struct RenderTargets { private D3D11_RENDER_TARGET_BLEND_DESC _e0; }
}

[StructLayout(LayoutKind.Sequential)]
internal struct D3D11_DEPTH_STENCILOP_DESC {
    public uint StencilFailOp, StencilDepthFailOp, StencilPassOp, StencilFunc;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D3D11_DEPTH_STENCIL_DESC {
    public int DepthEnable;
    public uint DepthWriteMask, DepthFunc;
    public int StencilEnable;
    public byte StencilReadMask, StencilWriteMask;
    public D3D11_DEPTH_STENCILOP_DESC FrontFace, BackFace;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D3D11_RASTERIZER_DESC {
    public uint FillMode, CullMode;
    public int FrontCounterClockwise, DepthBias;
    public float DepthBiasClamp, SlopeScaledDepthBias;
    public int DepthClipEnable, ScissorEnable, MultisampleEnable, AntialiasedLineEnable;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D3D11_SAMPLER_DESC {
    public uint Filter, AddressU, AddressV, AddressW;
    public float MipLODBias;
    public uint MaxAnisotropy, ComparisonFunc;
    public float BorderColor0, BorderColor1, BorderColor2, BorderColor3;
    public float MinLOD, MaxLOD;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D3D11_VIEWPORT {
    public float TopLeftX, TopLeftY, Width, Height, MinDepth, MaxDepth;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D3D11_RECT {
    public int left, top, right, bottom;
}

[StructLayout(LayoutKind.Sequential)]
internal struct DXGI_SAMPLE_DESC {
    public uint Count, Quality;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D3D11_TEXTURE2D_DESC {
    public uint Width, Height, MipLevels, ArraySize, Format;
    public DXGI_SAMPLE_DESC SampleDesc;
    public uint Usage, BindFlags, CPUAccessFlags, MiscFlags;
}

/// <summary>D3D11_SHADER_RESOURCE_VIEW_DESC for a Texture2D (the union's largest member is 16 bytes).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct D3D11_SHADER_RESOURCE_VIEW_DESC {
    public uint Format, ViewDimension;
    public uint MostDetailedMip, MipLevels, Union2, Union3;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D3D11_QUERY_DESC {
    public uint Query, MiscFlags;
}

/// <summary>16 bytes as d3d11.h lays it out (UINT64 then BOOL, padded to 8). Explicit, because GetData rejects any
///     other size (E_INVALIDARG) and a sequential layout's size follows the runtime's alignment of ulong, which is 4
///     on some x86 runtimes (12 bytes).</summary>
[StructLayout(LayoutKind.Explicit, Size = 16)]
internal struct D3D11_QUERY_DATA_TIMESTAMP_DISJOINT {
    [FieldOffset(0)] public ulong Frequency;
    [FieldOffset(8)] public int Disjoint;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D3D11_FEATURE_DATA_D3D11_OPTIONS {
    public int OutputMergerLogicOp, UAVOnlyRenderingForcedSampleCount, DiscardAPIsSeenByDriver,
        FlagsForUpdateAndCopySeenByDriver, ClearView, CopyWithOverlap, ConstantBufferPartialUpdate,
        ConstantBufferOffsetting, MapNoOverwriteOnDynamicConstantBuffer, MapNoOverwriteOnDynamicBufferSRV,
        MultisampleRTVWithForcedSampleCountOne, SAD4ShaderInstructions, ExtendedDoublesShaderInstructions,
        ExtendedResourceSharing;
}
