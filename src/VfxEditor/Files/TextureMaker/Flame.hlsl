uniform float cIntensity;
uniform float cWidth;
uniform float cScale;
float flameNoise(float3 p) {
  float3 i = floor(p);
  float4 a = dot(i, v3(1.0, 57.0, 21.0)) + v4(0.0, 57.0, 21.0, 78.0);
  float3 f = cos((p-i)*acos(-1.0)) * (-0.5) + 0.5;
  a = lerp(sin(cos(a)*a), sin(cos(1.0+a)*(1.0+a)), f.x);
  a.xy = lerp(a.xz, a.yw, f.y);
  return lerp(a.x, a.y, f.z);
}
float sphere(float3 p, float4 spr) {
  return length(spr.xyz-p) - spr.w;
}
float flame(float3 p) {
  float d = sphere(p * v3(1.0, 0.5, 1.0), v4(0.0, -1.0, 0.0, 1.0));
  return d + (flameNoise(p + v3(0.0, time*2.0, 0.0)) + flameNoise(p*3.0)*0.5)*0.25*p.y;
}
float scene(float3 p) {
  return min(100.0 - length(p), abs(flame(p)));
}
float4 raymarch(float3 org, float3 dir) {
  float d = 0.0, glow = 0.0, eps = 0.02;
  float3 p = org;
  bool glowed = false;
  for (int i=0; i<64; i++) {
    d = scene(p) + eps;
    p += d * dir;
    if (d > eps) {
      if (flame(p) < 0.0) {
        glowed = true;
      } else if (glowed) {
        glow = float(i)/64.0;
      }
    }
  }
  return v4(p, glow);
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
float2 v = -1.0 + 2.0 * Frag.xy / resolution.xy;
v.x *= resolution.x / resolution.y;
float3 org = v3(0.0, -2.0, 4.0);
float3 dir = normalize(v3(v.x*1.6 / cWidth, -v.y, -1.5 * cScale));
float4 p = raymarch(org, dir);
float glow = p.w;
float4 col = lerp(v4(0.0), v4(1.0), pow(glow*2.0*cIntensity, 4.0));
pout.color = col.xyz;
pout.opacity = col.w;
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
