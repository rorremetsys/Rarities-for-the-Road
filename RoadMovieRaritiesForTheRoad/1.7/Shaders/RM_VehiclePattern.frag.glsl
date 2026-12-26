#version 450

// Vehicle Framework material layout. See VehicleFramework-LICENSE.txt.
#include "MaskGate.glsl"

layout(location = 1) in vec2 vUv;
layout(location = 0) out vec4 outColor;

layout(set = 2, binding = 0) uniform MaterialUniforms
{
    vec4 _MainTex_ST; // @default = vec4(0.0, 0.0, 1.0, 1.0)
    vec4 _PatternTex_ST; // @default = vec4(0.0, 0.0, 1.0, 1.0)
    vec4 _ColorOne; // @color @default = vec4(1.0, 1.0, 1.0, 1.0)
    vec4 _ColorTwo; // @color @default = vec4(1.0, 1.0, 1.0, 1.0)
    vec4 _ColorThree; // @color @default = vec4(1.0, 1.0, 1.0, 1.0)
    float _TileNum; // @default = 1.0
    float _ScaleX; // @default = 1.0
    float _ScaleY; // @default = 1.0
    float _DisplacementX; // @default = 0.0
    float _DisplacementY; // @default = 0.0
    float _RM_LocalUV; // @default = 0.0
} paint;

layout(set = 2, binding = 1) uniform sampler2D _MainTex;
layout(set = 2, binding = 2) uniform sampler2D _MaskTex;
layout(set = 2, binding = 3) uniform sampler2D _PatternTex;

void main()
{
    vec2 uv = vUv * paint._MainTex_ST.zw + paint._MainTex_ST.xy;
    vec4 base = texture(_MainTex, uv);
    vec4 mask = texture(_MaskTex, uv);
    vec2 offset = vec2(paint._DisplacementX, paint._DisplacementY);
    vec2 anchor = mix(uv, vUv, paint._RM_LocalUV);
    vec2 tile = (anchor + offset) * paint._TileNum * vec2(paint._ScaleX, paint._ScaleY);
    vec2 patternUV = tile * paint._PatternTex_ST.zw + paint._PatternTex_ST.xy;
    vec3 weights = texture(_PatternTex, patternUV).rgb * (mask.r * MaskGate(mask));
    float bare = 1.0 - weights.r - weights.g - weights.b;
    vec4 tint = paint._ColorOne * weights.r + paint._ColorTwo * weights.g
              + paint._ColorThree * weights.b + vec4(bare);
    outColor = base * tint;

    // Keep fractional silhouette coverage. Empty texels must not write depth.
    if (outColor.a < 0.5 / 255.0)
        discard;
}
