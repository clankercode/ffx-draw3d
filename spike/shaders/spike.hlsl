cbuffer Frame : register(b0) { row_major float4x4 g_vp; };
struct VSIn { float3 pos : POSITION; float4 col : COLOR; };
struct VSOut { float4 pos : SV_Position; float4 col : COLOR; };
VSOut vs_main(VSIn i) { VSOut o; o.pos = mul(float4(i.pos, 1), g_vp); o.col = i.col; return o; }
float4 ps_main(VSOut i) : SV_Target0 { return i.col; }
