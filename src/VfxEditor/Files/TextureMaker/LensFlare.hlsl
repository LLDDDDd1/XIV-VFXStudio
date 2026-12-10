uniform float cRadius;
uniform float cRange;
uniform float cColor;
uniform float cPowerExponent;
#define dist 0.05
#define zoom 100.0
float3 tex2D(float2 uv) {
  if (uv.x == 0.0 || uv.y == 0.0 || uv.x == 1.0 || uv.y == 1.0) return v3(0.0);
  float d = distance(uv, v2(0.5));
  if (d >= dist) return v3(0.0);
  return v3(0.2 * ((dist - d)/dist), 0.4 * ((dist-d) / dist), 0.8 * ((dist-d) / dist));
}
uniform bool cToonEnable;
uniform float cToonDark;
uniform float cToonLight;

void effect() {
PSInput pin;
  pin.position = (Frag.xy * 2.0 - resolution) / min(resolution.x, resolution.y);
  pin.mouse = v2(mouse.x * 2.0 - 1.0, -mouse.y * 2.0 + 1.0);
  pin.coord = Frag.xy;
  pin.uv = Frag.xy / resolution;
  PSOutput pout;
  pout.color = v3(0.0);
  pout.opacity = 1.0;
float2 uv = pin.uv;
float tt = cRadius / abs(distance(uv, v2(0.5)) * zoom);
float v = cRange / abs(length((v2(0.5) - pin.uv) * v2(0.03, 1.0)) * (zoom * 10.0));
float3 finalColor = tex2D(uv) * 0.5 * cRadius;
tt = pow(tt, cPowerExponent);
v = pow(v, cPowerExponent);
finalColor += v3(2.0 * tt, 4.0 * tt, 8.0 * tt);
finalColor += v3(2.0 * v, 4.0 * v, 8.0 * v);
float x;
float2 D = 0.5 - pin.uv;
float3 o = v3(-D.x * 0.4, 0.0, D.x * 0.4);
float3 lx = v3(0.01, 0.01, 0.3);
float2 S = pin.uv - 0.5;
float2 m = 0.5 * S;
m.xy *= pow(4.0 * length(S), 1.0);
m.xy *= -2.0;
m.xy = 0.5 + m.xy;
float3 e = tex2D(m.xy);
S = (m.xy - 0.5) * 1.75;
e *= clamp(1.0 - dot(S,S), 0.0, 1.0);
float n = max(e.x, max(e.y, e.z)), c = n / (1.0 + n);
e.xyz *= c;
finalColor += e;
float3 gray = v3(rgb2gray(finalColor));
pout.color = lerp(gray, finalColor, cColor);
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
