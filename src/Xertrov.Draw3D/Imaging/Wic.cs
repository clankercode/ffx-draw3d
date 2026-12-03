using System.Runtime.InteropServices;
using Xertrov.Draw3D.Interop;

namespace Xertrov.Draw3D.Imaging;

internal static unsafe class Wic {
    private static readonly Guid FactoryClsid = new("cacaf262-9370-4615-a13b-9f5539da4c0a");
    private static readonly Guid FactoryIid = new("ec5ec8a9-c395-4314-9c77-54d7a935ff70");
    private static readonly Guid Rgba8 = new("f5c7ad2d-6a8d-43dd-a7a8-a29935261ae9");

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoInitializeEx(void* reserved, uint mode);
    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern void CoUninitialize();
    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoCreateInstance(Guid* clsid, void* outer, uint context, Guid* iid, void** obj);

    public static void EnterMta() => Check(CoInitializeEx(null, 0), "CoInitializeEx(MTA)");
    public static void LeaveMta() => CoUninitialize();

    public static byte[] Decode(string path, out int width, out int height) {
        void* factory = null, decoder = null, frame = null, converter = null;
        try {
            Guid clsid = FactoryClsid, iid = FactoryIid;
            Check(CoCreateInstance(&clsid, null, 1, &iid, &factory), "CoCreateInstance(WIC)");
            fixed (char* file = path) {
                Check(((delegate* unmanaged[Stdcall]<void*, char*, Guid*, uint, uint, void**, int>)Com.Fn(factory, Slots.WicDecoderFromFilename))
                    (factory, file, null, 0x80000000, 0, &decoder), "WIC decoder");
            }
            Check(((delegate* unmanaged[Stdcall]<void*, uint, void**, int>)Com.Fn(decoder, Slots.WicFrame))(decoder, 0, &frame), "WIC GetFrame");
            Check(((delegate* unmanaged[Stdcall]<void*, void**, int>)Com.Fn(factory, Slots.WicFormatConverter))(factory, &converter), "WIC format converter");
            Guid format = Rgba8;
            Check(((delegate* unmanaged[Stdcall]<void*, void*, Guid*, uint, void*, double, uint, int>)Com.Fn(converter, Slots.WicConvertInitialize))
                (converter, frame, &format, 0, null, 0, 0), "WIC RGBA8");
            return ReadPixels(converter, out width, out height);
        } finally {
            Com.Release(converter); Com.Release(frame); Com.Release(decoder); Com.Release(factory);
        }
    }

    private static byte[] ReadPixels(void* converter, out int width, out int height) {
        uint w, h;
        Check(((delegate* unmanaged[Stdcall]<void*, uint*, uint*, int>)Com.Fn(converter, Slots.WicSize))(converter, &w, &h), "WIC GetSize");
        width = (int)w; height = (int)h;
        Image.ValidateSize(width, height);
        byte[] pixels = new byte[width * height * 4];
        fixed (byte* body = pixels) {
            Check(((delegate* unmanaged[Stdcall]<void*, void*, uint, uint, byte*, int>)Com.Fn(converter, Slots.WicCopyPixels))
                (converter, null, w * 4, (uint)pixels.Length, body), "WIC CopyPixels");
        }
        return pixels;
    }

    private static void Check(int hr, string step) {
        if (hr < 0) { throw new InvalidDataException($"{step} failed (0x{hr:X8})"); }
    }
}
