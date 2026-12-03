namespace Xertrov.Draw3D.Interop;

/// <summary>COM vtable slots draw3d calls (design 7). The order is the COM ABI, taken from the Windows SDK headers'
///     vtables (mingw-w64's IDL-generated d3d11.h and d3d11_1.h list the same order); <c>InteropSlotTests</c> pins
///     every number next to its method name, so a review can diff them against the headers.</summary>
internal static class Slots {
    // IUnknown
    public const int QueryInterface = 0, AddRef = 1, Release = 2;

    // WIC (wincodec.h): IWICImagingFactory, IWICBitmapDecoder, IWICBitmapSource, IWICFormatConverter
    public const int WicDecoderFromFilename = 3, WicFormatConverter = 10, WicFrame = 13,
        WicSize = 3, WicCopyPixels = 7, WicConvertInitialize = 8;

    // ID3D11DeviceChild
    public const int GetDevice = 3;

    // ID3D11Device
    public const int CreateBuffer = 3, CreateTexture2D = 5, CreateShaderResourceView = 7, CreateRenderTargetView = 9,
        CreateDepthStencilView = 10, CreateInputLayout = 11, CreateVertexShader = 12, CreatePixelShader = 15,
        CreateBlendState = 20, CreateDepthStencilState = 21, CreateRasterizerState = 22, CreateSamplerState = 23,
        CreateQuery = 24, CheckFeatureSupport = 33, GetFeatureLevel = 37, GetCreationFlags = 38,
        GetDeviceRemovedReason = 39;

    // ID3D11DeviceContext
    public const int VSSetConstantBuffers = 7, PSSetShaderResources = 8, PSSetShader = 9, PSSetSamplers = 10,
        VSSetShader = 11, DrawIndexed = 12, Draw = 13, Map = 14, Unmap = 15, PSSetConstantBuffers = 16,
        IASetInputLayout = 17, IASetVertexBuffers = 18, IASetIndexBuffer = 19, GSSetConstantBuffers = 22,
        GSSetShader = 23, IASetPrimitiveTopology = 24, VSSetShaderResources = 25, VSSetSamplers = 26, Begin = 27,
        End = 28, GetData = 29, OMSetRenderTargets = 33, OMSetRenderTargetsAndUnorderedAccessViews = 34,
        OMSetBlendState = 35, OMSetDepthStencilState = 36, RSSetState = 43, RSSetViewports = 44,
        RSSetScissorRects = 45, CopyResource = 47, HSSetShader = 60, DSSetShader = 64, VSGetConstantBuffers = 72,
        PSGetShaderResources = 73, PSGetShader = 74, PSGetSamplers = 75, VSGetShader = 76, PSGetConstantBuffers = 77,
        IAGetInputLayout = 78, IAGetVertexBuffers = 79, IAGetIndexBuffer = 80, GSGetShader = 82,
        IAGetPrimitiveTopology = 83, OMGetRenderTargets = 89, OMGetRenderTargetsAndUnorderedAccessViews = 90,
        OMGetBlendState = 91, OMGetDepthStencilState = 92, RSGetState = 94, RSGetViewports = 95,
        RSGetScissorRects = 96, HSGetShader = 98, DSGetShader = 102;

    // ID3D11View
    public const int ViewGetResource = 7;

    // ID3D11Texture2D (after ID3D11Resource's GetType 7, SetEvictionPriority 8, GetEvictionPriority 9)
    public const int Texture2DGetDesc = 10;

    /// <summary>Every slot above with its interface and method name (the pinned table the test checks).</summary>
    public static readonly (string Interface, string Method, int Slot)[] All = [
        ("IWICImagingFactory", "CreateDecoderFromFilename", WicDecoderFromFilename),
        ("IWICImagingFactory", "CreateFormatConverter", WicFormatConverter), ("IWICBitmapDecoder", "GetFrame", WicFrame),
        ("IWICFormatConverter", "GetSize", WicSize), ("IWICFormatConverter", "CopyPixels", WicCopyPixels),
        ("IWICFormatConverter", "Initialize", WicConvertInitialize),
        ("IUnknown", "QueryInterface", QueryInterface), ("IUnknown", "AddRef", AddRef), ("IUnknown", "Release", Release),
        ("ID3D11DeviceChild", "GetDevice", GetDevice),
        ("ID3D11Device", "CreateBuffer", CreateBuffer), ("ID3D11Device", "CreateTexture2D", CreateTexture2D),
        ("ID3D11Device", "CreateShaderResourceView", CreateShaderResourceView),
        ("ID3D11Device", "CreateRenderTargetView", CreateRenderTargetView),
        ("ID3D11Device", "CreateDepthStencilView", CreateDepthStencilView),
        ("ID3D11Device", "CreateInputLayout", CreateInputLayout), ("ID3D11Device", "CreateVertexShader", CreateVertexShader),
        ("ID3D11Device", "CreatePixelShader", CreatePixelShader), ("ID3D11Device", "CreateBlendState", CreateBlendState),
        ("ID3D11Device", "CreateDepthStencilState", CreateDepthStencilState),
        ("ID3D11Device", "CreateRasterizerState", CreateRasterizerState),
        ("ID3D11Device", "CreateSamplerState", CreateSamplerState), ("ID3D11Device", "CreateQuery", CreateQuery),
        ("ID3D11Device", "CheckFeatureSupport", CheckFeatureSupport), ("ID3D11Device", "GetFeatureLevel", GetFeatureLevel),
        ("ID3D11Device", "GetCreationFlags", GetCreationFlags), ("ID3D11Device", "GetDeviceRemovedReason", GetDeviceRemovedReason),
        ("ID3D11DeviceContext", "VSSetConstantBuffers", VSSetConstantBuffers),
        ("ID3D11DeviceContext", "PSSetShaderResources", PSSetShaderResources),
        ("ID3D11DeviceContext", "PSSetShader", PSSetShader), ("ID3D11DeviceContext", "PSSetSamplers", PSSetSamplers),
        ("ID3D11DeviceContext", "VSSetShader", VSSetShader), ("ID3D11DeviceContext", "DrawIndexed", DrawIndexed),
        ("ID3D11DeviceContext", "Draw", Draw), ("ID3D11DeviceContext", "Map", Map), ("ID3D11DeviceContext", "Unmap", Unmap),
        ("ID3D11DeviceContext", "PSSetConstantBuffers", PSSetConstantBuffers),
        ("ID3D11DeviceContext", "IASetInputLayout", IASetInputLayout),
        ("ID3D11DeviceContext", "IASetVertexBuffers", IASetVertexBuffers),
        ("ID3D11DeviceContext", "IASetIndexBuffer", IASetIndexBuffer),
        ("ID3D11DeviceContext", "GSSetConstantBuffers", GSSetConstantBuffers),
        ("ID3D11DeviceContext", "GSSetShader", GSSetShader),
        ("ID3D11DeviceContext", "IASetPrimitiveTopology", IASetPrimitiveTopology),
        ("ID3D11DeviceContext", "VSSetShaderResources", VSSetShaderResources),
        ("ID3D11DeviceContext", "VSSetSamplers", VSSetSamplers), ("ID3D11DeviceContext", "Begin", Begin),
        ("ID3D11DeviceContext", "End", End), ("ID3D11DeviceContext", "GetData", GetData),
        ("ID3D11DeviceContext", "OMSetRenderTargets", OMSetRenderTargets),
        ("ID3D11DeviceContext", "OMSetRenderTargetsAndUnorderedAccessViews", OMSetRenderTargetsAndUnorderedAccessViews),
        ("ID3D11DeviceContext", "OMSetBlendState", OMSetBlendState),
        ("ID3D11DeviceContext", "OMSetDepthStencilState", OMSetDepthStencilState),
        ("ID3D11DeviceContext", "RSSetState", RSSetState), ("ID3D11DeviceContext", "RSSetViewports", RSSetViewports),
        ("ID3D11DeviceContext", "RSSetScissorRects", RSSetScissorRects),
        ("ID3D11DeviceContext", "CopyResource", CopyResource),
        ("ID3D11DeviceContext", "HSSetShader", HSSetShader), ("ID3D11DeviceContext", "DSSetShader", DSSetShader),
        ("ID3D11DeviceContext", "VSGetConstantBuffers", VSGetConstantBuffers),
        ("ID3D11DeviceContext", "PSGetShaderResources", PSGetShaderResources),
        ("ID3D11DeviceContext", "PSGetShader", PSGetShader), ("ID3D11DeviceContext", "PSGetSamplers", PSGetSamplers),
        ("ID3D11DeviceContext", "VSGetShader", VSGetShader),
        ("ID3D11DeviceContext", "PSGetConstantBuffers", PSGetConstantBuffers),
        ("ID3D11DeviceContext", "IAGetInputLayout", IAGetInputLayout),
        ("ID3D11DeviceContext", "IAGetVertexBuffers", IAGetVertexBuffers),
        ("ID3D11DeviceContext", "IAGetIndexBuffer", IAGetIndexBuffer),
        ("ID3D11DeviceContext", "GSGetShader", GSGetShader),
        ("ID3D11DeviceContext", "IAGetPrimitiveTopology", IAGetPrimitiveTopology),
        ("ID3D11DeviceContext", "OMGetRenderTargets", OMGetRenderTargets),
        ("ID3D11DeviceContext", "OMGetRenderTargetsAndUnorderedAccessViews", OMGetRenderTargetsAndUnorderedAccessViews),
        ("ID3D11DeviceContext", "OMGetBlendState", OMGetBlendState),
        ("ID3D11DeviceContext", "OMGetDepthStencilState", OMGetDepthStencilState),
        ("ID3D11DeviceContext", "RSGetState", RSGetState), ("ID3D11DeviceContext", "RSGetViewports", RSGetViewports),
        ("ID3D11DeviceContext", "RSGetScissorRects", RSGetScissorRects),
        ("ID3D11DeviceContext", "HSGetShader", HSGetShader), ("ID3D11DeviceContext", "DSGetShader", DSGetShader),
        ("ID3D11View", "GetResource", ViewGetResource),
        ("ID3D11Texture2D", "GetDesc", Texture2DGetDesc),
    ];
}
