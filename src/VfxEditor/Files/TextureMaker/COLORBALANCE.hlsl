uniform float3 cColorBalanceShadows;
uniform float3 cColorBalanceMidtones;
uniform float3 cColorBalanceHighlights;
uniform bool cColorBalancePreserveLuminosity;

void effect() {
PSInput pin;
  pin.position = (Frag.xy * 2.0 - resolution) / min(resolution.x, resolution.y);
  pin.mouse = v2(mouse.x * 2.0 - 1.0, -mouse.y * 2.0 + 1.0);
  pin.coord = Frag.xy;
  pin.uv = Frag.xy / resolution;
  PSOutput pout;
  pout.color = v3(0.0);
  pout.opacity = 1.0;
float4 texel = SAMPLE(tDiffuse, pin.uv);
float lightness = rgb2l(texel.rgb);
const float a = 0.25;
const float b = 0.333;
const float scale = 0.7;
float c1 = clamp((lightness - b) / -a + 0.5, 0.0, 1.0);
float c2 = clamp((lightness - b) / a + 0.5, 0.0, 1.0);
float c3 = clamp((lightness + b - 1.0) / -a + 0.5, 0.0, 1.0);
float c4 = clamp((lightness + b - 1.0) / a + 0.5, 0.0, 1.0);
float3 shadows = cColorBalanceShadows * (c1 * scale);
float3 midtones = cColorBalanceMidtones * (c2 * c3 * scale);
float3 highlights = cColorBalanceHighlights * (c4 * scale);
float3 newColor = texel.rgb + shadows + midtones + highlights;
newColor = clamp(newColor, 0.0, 1.0);
if (cColorBalancePreserveLuminosity) {
  float3 newHSL = rgb2hsl(newColor);
  pout.color = hsl2rgb(v3(newHSL.x, newHSL.y, lightness));
} else {
  pout.color = newColor.xyz;
}
pout.opacity = texel.w;
Out = v4(pout.color, pout.opacity);
}
