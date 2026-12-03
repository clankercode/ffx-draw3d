// fxcw: a minimal D3DCompile command-line wrapper, run under wine with Microsoft's d3dcompiler_47.dll (not committed).
// Build: x86_64-w64-mingw32-gcc -O2 -o fxcw.exe fxcw.c
// Use:   wine64 fxcw.exe <d3dcompiler_47.dll> <in.hlsl> <entry> <target> <out.dxbc>
#include <windows.h>
#include <stdio.h>
#include <stdlib.h>
typedef struct ID3DBlobVtbl { void* qi; ULONG (__stdcall *AddRef)(void*); ULONG (__stdcall *Release)(void*); void* (__stdcall *GetBufferPointer)(void*); SIZE_T (__stdcall *GetBufferSize)(void*); } ID3DBlobVtbl;
typedef struct ID3DBlob { ID3DBlobVtbl* v; } ID3DBlob;
typedef HRESULT (WINAPI *PD3DCompile)(const void*, SIZE_T, const char*, const void*, void*, const char*, const char*, UINT, UINT, ID3DBlob**, ID3DBlob**);
int main(int argc, char** argv) {
  if (argc < 6) { fprintf(stderr, "usage: fxcw <dll> <in.hlsl> <entry> <target> <out>\n"); return 2; }
  HMODULE m = LoadLibraryA(argv[1]); if (!m) { fprintf(stderr, "load %s failed %lu\n", argv[1], GetLastError()); return 3; }
  PD3DCompile c = (PD3DCompile)GetProcAddress(m, "D3DCompile"); if (!c) return 4;
  FILE* f = fopen(argv[2], "rb"); if (!f) return 5; fseek(f, 0, SEEK_END); long n = ftell(f); fseek(f, 0, SEEK_SET);
  char* src = malloc(n); fread(src, 1, n, f); fclose(f);
  ID3DBlob *code = 0, *err = 0;
  HRESULT hr = c(src, n, argv[2], 0, 0, argv[3], argv[4], (1<<15) /*OPTIMIZATION_LEVEL3*/ | (1<<18) /*WARNINGS_ARE_ERRORS*/, 0, &code, &err);
  if (err) { fwrite(err->v->GetBufferPointer(err), 1, err->v->GetBufferSize(err), stderr); }
  if (FAILED(hr)) { fprintf(stderr, "hr=0x%08lx\n", hr); return 6; }
  FILE* o = fopen(argv[5], "wb"); fwrite(code->v->GetBufferPointer(code), 1, code->v->GetBufferSize(code), o); fclose(o);
  return 0;
}
