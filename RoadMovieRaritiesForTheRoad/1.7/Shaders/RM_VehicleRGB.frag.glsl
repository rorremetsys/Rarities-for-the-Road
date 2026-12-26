#version 450

// Vehicle Framework material layout. See VehicleFramework-LICENSE.txt.
#include "MaskGate.glsl"

layout(location = 1) in vec2 vUv;
layout(location = 0) out vec4 outColor;

layout(set = 2, binding = 0) uniform MaterialUniforms
{
    vec4 _MainTex_ST; // @default = vec4(0.0, 0.0, 1.0, 1.0)
    vec4 _ColorOne; // @color @default = vec4(1.0, 1.0, 1.0, 1.0)
    vec4 _ColorTwo; // @color @default = vec4(1.0, 1.0, 1.0, 1.0)
    vec4 _ColorThree; // @color @default = vec4(1.0, 1.0, 1.0, 1.0)
} paint;

layout(set = 2, binding = 1) uniform sampler2D _MainTex;
layout(set = 2, binding = 2) uniform sampler2D _MaskTex;

void main()
{
    vec2 uv = vUv * paint._MainTex_ST.zw + paint._MainTex_ST.xy;
    vec4 base = texture(_MainTex, uv);
    vec4 mask = texture(_MaskTex, uv);
    vec3 weights = mask.rgb * MaskGate(mask);
    float bare = 1.0 - weights.r - weights.g - weights.b;
    vec4 tint = paint._ColorOne * weights.r + paint._ColorTwo * weights.g
              + paint._ColorThree * weights.b + vec4(bare);
    outColor = base * tint;

    // Keep fractional silhouette coverage. Empty texels must not write depth.
    if (outColor.a < 0.5 / 255.0)
        discard;
}
