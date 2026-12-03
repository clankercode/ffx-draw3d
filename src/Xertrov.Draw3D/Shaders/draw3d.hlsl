// draw3d shaders (design 5.4, 7). Shader model 4.0 (feature level 10_0+). Compiled by scripts/build-shaders.sh into
// Shaders/Dxbc.g.cs; ShaderHashTests fails when this file changes without a rebuild.
//
// Space: vertex positions are game space; Frame.VP maps game space to D3D clip space (z 0..w), row vectors.
// Anchored vertices store a position relative to the anchor; Anchors[slot] is the anchor's position this frame.
// Every pixel shader writes SV_Target0 only (slot 1, the game's normals target, is masked by the blend state).

cbuffer Frame : register(b0) {
    row_major float4x4 VP;     // game -> D3D clip
    float2 Viewport;           // pixels of the bound render target
    float2 InvViewport;
    float  Time;               // seconds, wraps every hour (pulse animation)
    float  BiasB;              // B of clip z = A*w + B (depth bias, LineExpansion.BiasZ)
    float  PixelScale;         // pixel sizes are given for a 1080-line target: Viewport.y / 1080
    float  FocalY;             // NDC height of one world unit at clip w = 1 (CameraMath.FocalY)
    float3 Eye;                // camera position, game space
    float  pad1;
};

cbuffer Anchors : register(b1) {
    float4 AnchorPos[256];     // xyz = position (game space); w = 1 when valid
};

cbuffer Item : register(b2) {
    row_major float4x4 World;  // meshes only
    float4 Tint;               // multiplies colours (retained tint, x-ray dimming)
    float4 Outline;            // text outline colour
    float  Pulse;              // 1 = pulse the alpha
    float3 Plane;              // world-width lines of a flat shape: the plane's unit normal (else 0)
    float4 Extra;              // x: lines: the dash gap (world units)
                               // y, z: world-size items: min and max on-screen size in pixels (0 = none)
                               // w: lines and points: softness 0..1 (how far in from the edge the fade starts)
    float4 Accent;             // plates: the stripe colour (Outline is the border colour)
    float4 Shape;              // plates: x corner radius, y border width, z stripe width (draw3d pixels)
};

Texture2D Tex : register(t0);
SamplerState Smp : register(s0);

static const float NEAR_W = 1e-3;

// ---- helpers ----

float3 anchored(float3 p, float slot) {
    if (slot < 0) { return p; }
    return p + AnchorPos[(uint)slot].xyz;
}

float anchor_valid(float slot) {
    return slot < 0 ? 1.0 : AnchorPos[(uint)slot].w;
}

float4 bias(float4 clip, float depth_bias) {
    float f = clamp(depth_bias, 0.0, 0.5);
    clip.z += BiasB * f / (1.0 - f);
    return clip;
}

// moves p along the segment towards o until w >= NEAR_W (returns p unchanged when it is in front)
float4 clip_near(float4 p, float4 o) {
    if (p.w >= NEAR_W) { return p; }
    float t = (NEAR_W - p.w) / (o.w - p.w);
    return lerp(p, o, saturate(t));
}

float4 cull_vertex() { return float4(0, 0, 0, -1); }   // outside every clip plane: the primitive is dropped

// the factor that brings an on-screen size of size_px into [Extra.y, Extra.z] (0 = no limit on that side)
float clamp_scale(float size_px) {
    if (size_px <= 1e-6) { return 1.0; }
    float s = size_px;
    if (Extra.y > 0) { s = max(s, Extra.y); }
    if (Extra.z > 0) { s = min(s, Extra.z); }
    return s / size_px;
}

float pulse_alpha(float on) {
    return on > 0.5 ? (0.78 + 0.22 * sin(Time * 4.0)) : 1.0;
}

float4 unpack_tint(float4 rgba) { return rgba * Tint; }

// ---- lines: a segment is 4 vertices, expanded to a quad in clip space ----

// +1 at one end of a segment and -1 at the other (exact: both ends compare the same two raw positions). The recorder
// flips Side with the end, so side * lex_sign is the corner's geometric side, the same at both ends of the segment.
float lex_sign(float3 p, float3 o) {
    if (p.x != o.x) { return p.x < o.x ? 1.0 : -1.0; }
    if (p.y != o.y) { return p.y < o.y ? 1.0 : -1.0; }
    return p.z < o.z ? 1.0 : -1.0;
}

struct LineIn {
    float3 p      : POSITION0;
    float3 other  : POSITION1;
    float  side   : TEXCOORD0;
    float  width  : TEXCOORD1;   // > 0 pixels, < 0 world units
    float4 rgba   : COLOR0;
    float  dbias  : TEXCOORD2;
    float  slot   : TEXCOORD3;
    float2 dash   : TEXCOORD4;   // distance along the path at this end, dash length (0 = solid)
};

struct LineOut {
    float4 pos  : SV_Position;
    float4 rgba : COLOR0;
    float2 dash : TEXCOORD0;
    float2 edge : TEXCOORD1;     // x: signed pixels from the centre line, y: the quad's half width in pixels
};

static const float MIN_BAND_HALF_PX = 1.0;   // in-plane bands stay at least ~1 px wide on screen (grazing views)

LineOut vs_line(LineIn i) {
    LineOut o;
    float3 a = anchored(i.p, i.slot), b = anchored(i.other, i.slot);
    o.rgba = unpack_tint(i.rgba);
    o.dash = i.dash;
    o.edge = 0;
    float4 ca = mul(float4(a, 1), VP), cb = mul(float4(b, 1), VP);
    if ((ca.w < NEAR_W && cb.w < NEAR_W) || anchor_valid(i.slot) < 0.5) { o.pos = cull_vertex(); return o; }
    float s = lex_sign(i.p, i.other);
    float g = i.side * s;                                   // the corner's geometric side (the same at both ends)
    float4 p = clip_near(ca, cb), q = clip_near(cb, ca);
    float2 sp = p.xy / p.w * Viewport * 0.5, sq = q.xy / q.w * Viewport * 0.5;
    float2 d = sq - sp;
    float len = length(d);
    float2 dir = len > 1e-4 ? d / len : float2(1, 0);
    float2 n = float2(-dir.y, dir.x);
    if (i.width < 0 && dot(Plane, Plane) > 0.5) {
        // a world-width line of a flat shape (rings, grids): widened within its plane in world units, so the band's
        // depth follows the surface it lies on (screen-space widening sinks half the band at grazing angles)
        float3 sv = cross((b - a) * s, Plane);              // the same vector at both ends
        float svl = length(sv);
        if (svl > 1e-6) {
            float hw = -i.width * 0.5;
            float3 off = sv * (g * hw / svl);
            float4 wa = mul(float4(a + off, 1), VP), wb = mul(float4(b + off, 1), VP);
            float4 wp = wa.w >= NEAR_W ? wa : (wb.w >= NEAR_W ? clip_near(wa, wb) : p);
            // at least MIN_BAND_HALF_PX from the centre line on screen, pushed along the side the band projects to
            // (n * s is the same screen normal at both ends, so both corners of a side move the same way)
            float2 nc = n * s;
            float along = dot(wp.xy / wp.w * Viewport * 0.5 - sp, nc * g);
            float2 side_dir = nc * g * (along >= 0 ? 1.0 : -1.0);
            float perp = abs(along);
            if (perp < MIN_BAND_HALF_PX) { wp.xy += side_dir * (MIN_BAND_HALF_PX - perp) * InvViewport * 2.0 * wp.w; }
            o.edge = float2(g * hw, hw);                    // world units (the pixel shader works in derivatives)
            o.pos = bias(wp, i.dbias);
            return o;
        }
    }
    float line_px = i.width > 0 ? i.width * PixelScale : -i.width * FocalY * Viewport.y * 0.5 / p.w;
    if (i.width < 0) { line_px *= clamp_scale(line_px); }
    float half_px = max(line_px, 1.0) * 0.5 + 0.5;         // at least 1 px, + 0.5 px for the anti-aliased fringe
    o.edge = float2(g * half_px, half_px);
    o.rgba.a *= saturate(line_px);                          // sub-pixel lines fade instead of thinning
    float2 off = n * i.side * half_px;
    p.xy += off * InvViewport * 2.0 * p.w;
    o.pos = bias(p, i.dbias);
    return o;
}

float4 ps_line(LineOut i) : SV_Target0 {
    float4 c = i.rgba;
    float fw = max(fwidth(i.edge.x), 1e-6);      // the edge coordinate's change per pixel (pixels or world units)
    if (i.dash.y > 0) {
        float gap = Extra.x > 0 ? Extra.x : i.dash.y;
        float period = i.dash.y + gap;
        if (i.dash.x - floor(i.dash.x / period) * period > i.dash.y) { discard; }
    }
    c.a *= saturate((i.edge.y - abs(i.edge.x)) / fw);   // 1 inside, a 1 px ramp at the fringe
    if (Extra.w > 0 && i.edge.y > 0) {                   // softness: fades from (1 - softness) of the half width out
        c.a *= 1.0 - smoothstep(1.0 - Extra.w, 1.0, abs(i.edge.x) / i.edge.y);
    }
    if (c.a <= 0) { discard; }
    return c;
}

// ---- quads: billboards, points, glyphs, plates (4 vertices, expanded around the projected centre) ----

struct QuadIn {
    float3 centre : POSITION0;
    float2 offset : TEXCOORD0;   // pixels (mode 0) or world units (mode 1), x right, y down
    float2 uv     : TEXCOORD1;
    float4 rgba   : COLOR0;
    float  dbias  : TEXCOORD2;
    float  slot   : TEXCOORD3;
    float  mode   : TEXCOORD4;
};

struct QuadOut {
    float4 pos  : SV_Position;
    float4 rgba : COLOR0;
    float2 uv   : TEXCOORD0;
    float2 size : TEXCOORD1;     // the quad's size in pixels (plates: rounded corners)
};

QuadOut vs_quad(QuadIn i) {
    QuadOut o;
    float3 c = anchored(i.centre, i.slot);
    float4 p = mul(float4(c, 1), VP);
    o.rgba = unpack_tint(i.rgba);
    o.rgba.a *= pulse_alpha(Pulse);
    o.uv = i.uv;
    if (p.w < NEAR_W || anchor_valid(i.slot) < 0.5) { o.pos = cull_vertex(); o.size = 0; return o; }
    float2 px;
    if (i.mode > 0.5) {
        px = i.offset * FocalY * Viewport.y * 0.5 / p.w;   // world units at this distance
        // the square's on-screen size: world-size quads are centred squares, so the corner distance is half the
        // size times sqrt(2) whatever the rotation
        px *= clamp_scale(length(i.offset) * 1.41421356 * FocalY * Viewport.y * 0.5 / p.w);
    } else {
        px = i.offset * PixelScale;
    }
    o.size = abs(px) * 2.0;
    p.xy += float2(px.x, -px.y) * InvViewport * 2.0 * p.w;
    o.pos = bias(p, i.dbias);
    return o;
}

float4 ps_quad_color(QuadOut i) : SV_Target0 { return i.rgba; }

float4 sample_colour(float2 uv, float4 colour) {
    float4 t = Tex.Sample(Smp, uv);
    if (Extra.w < 0) { t.rgb = t.a > 0 ? saturate(t.rgb / t.a) : 0; }
    if (Extra.w == 1) { t.rgb *= t.a; }
    if (Extra.w > 0) { t.rgb *= colour.a; }
    return t * colour;
}

float4 ps_quad_tex(QuadOut i) : SV_Target0 { return sample_colour(i.uv, i.rgba); }

float4 ps_point(QuadOut i) : SV_Target0 {
    float2 d = i.uv * 2.0 - 1.0;
    float r = length(d);
    float aa = fwidth(r);
    float inner = min(1.0 - aa, 1.0 - saturate(Extra.w));   // softness: the fade starts further in
    float a = 1.0 - smoothstep(inner, 1.0, r);
    if (a <= 0) { discard; }
    return float4(i.rgba.rgb, i.rgba.a * a);
}

// signed-distance-field text: atlas texel = 128 + d / SPREAD * 127 (scripts/make-font.py)
float4 ps_text(QuadOut i) : SV_Target0 {
    float d = (Tex.Sample(Smp, i.uv).r * 255.0 - 128.0) / 127.0;   // -1..1 = -SPREAD..SPREAD texels
    float w = max(fwidth(d), 1e-4);
    float fill = smoothstep(-w, w, d);
    float edge = smoothstep(-w, w, d + 0.4);                        // outline ~2.4 atlas texels wide
    float4 ol = Outline * Tint;                                        // the outline dims with the text (x-ray)
    float4 c = lerp(float4(ol.rgb, ol.a * edge), i.rgba, fill);
    if (c.a <= 0.002) { discard; }
    return c;
}

// a rounded rectangle filling the quad (label plates): the fill (vertex colours: a vertical gradient), a stripe along
// the left edge (Accent), a border inside the edge (Outline). Sizes come from Shape in draw3d pixels, scaled to the
// target; the quad's own size from the uv derivatives (exact for a screen-aligned quad).
float4 ps_plate(QuadOut i) : SV_Target0 {
    float2 size = 1.0 / max(float2(abs(ddx(i.uv.x)), abs(ddy(i.uv.y))), 1e-6);   // pixels per uv unit = the quad's size
    float2 half_size = size * 0.5;
    float2 p = (i.uv - 0.5) * size;                                     // pixels from the centre, y down
    float radius = min(Shape.x * PixelScale, min(half_size.x, half_size.y));
    float2 q = abs(p) - (half_size - radius);
    float dist = length(max(q, 0)) + min(max(q.x, q.y), 0) - radius;    // signed distance to the rounded edge, < 0 inside
    float cover = saturate(0.5 - dist);
    if (cover <= 0) { discard; }
    float4 c = i.rgba;
    float stripe = Shape.z * PixelScale;
    if (stripe > 0 && Accent.a > 0) { c = lerp(c, Accent * Tint, saturate(stripe - (p.x + half_size.x) + 0.5)); }
    float border = Shape.y * PixelScale;
    // dist runs from 0 at the edge to -half inside: the border is the band dist > -border, with a 1 px ramp
    if (border > 0 && Outline.a > 0) { c = lerp(c, Outline * Tint, saturate(dist + border + 0.5)); }
    c.a *= cover;
    if (c.a <= 0.002) { discard; }
    return c;
}

// ---- triangles and meshes ----

struct MeshIn {
    float3 p     : POSITION0;
    float3 n     : NORMAL0;
    float2 uv    : TEXCOORD0;
    float4 rgba  : COLOR0;
    float  slot  : TEXCOORD1;
    float  dbias : TEXCOORD2;
};

struct MeshOut {
    float4 pos  : SV_Position;
    float4 rgba : COLOR0;
    float2 uv   : TEXCOORD0;
    float3 n    : TEXCOORD1;
    float3 w    : TEXCOORD2;     // world position (lighting)
};

MeshOut vs_mesh(MeshIn i) {
    MeshOut o;
    float3 wp = mul(float4(i.p, 1), World).xyz;
    float slot = Extra.z < 0 ? Extra.y : i.slot;
    wp = anchored(wp, slot);
    float4 p = mul(float4(wp, 1), VP);
    o.rgba = unpack_tint(i.rgba);
    o.rgba.a *= pulse_alpha(Pulse);
    o.uv = i.uv;
    o.n = mul(float4(i.n, 0), World).xyz;
    o.w = wp;
    o.pos = anchor_valid(slot) < 0.5 ? cull_vertex() : bias(p, i.dbias + (Extra.z < 0 ? Extra.x : 0));
    return o;
}

// a fixed key light from above and behind the camera, plus ambient (game space: y down)
float shade(float3 n, float3 wp) {
    float3 nn = normalize(n);
    float3 to_eye = normalize(Eye - wp);
    if (dot(nn, to_eye) < 0) { nn = -nn; }                         // two-sided
    float3 key = normalize(to_eye + float3(0, -1.2, 0));
    return 0.45 + 0.55 * saturate(dot(nn, key));
}

float4 ps_mesh_color(MeshOut i) : SV_Target0 { return i.rgba; }

float4 ps_mesh_tex(MeshOut i) : SV_Target0 { return sample_colour(i.uv, i.rgba); }

float4 ps_mesh_lit(MeshOut i) : SV_Target0 { return float4(i.rgba.rgb * shade(i.n, i.w), i.rgba.a); }

float4 ps_mesh_lit_tex(MeshOut i) : SV_Target0 {
    float4 t = sample_colour(i.uv, i.rgba);
    return float4(t.rgb * shade(i.n, i.w), t.a);
}
