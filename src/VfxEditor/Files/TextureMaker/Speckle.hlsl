uniform bool cToonEnable;
uniform float cToonDark;
uniform float cToonLight;
uniform float cRadius;
uniform float cScale;
uniform float cDensity;
float2 cellular2x2x2(float3 P) {
  #define K 0.142957142857 
  #define Ko 0.428571428571 
  #define K2 0.020408163265306 
  #define Kz 0.166666666667 
  #define Kzo 0.416666666667 
  #define jitter 0.8 
  float3 Pi = gmod(floor(P), 289.0);
  float3 Pf = frac(P);
  float4 Pfx = Pf.x + v4(0.0, -1.0, 0.0, -1.0);
  float4 Pfy = Pf.y + v4(0.0, 0.0, -1.0, -1.0);
  float4 p = permute(Pi.x + v4(0.0, 1.0, 0.0, 1.0));
  p = permute(p + Pi.y + v4(0.0, 0.0, 1.0, 1.0));
  float4 p1 = permute(p + Pi.z); 
  float4 p2 = permute(p + Pi.z + v4(1.0)); 
  float4 ox1 = frac(p1*K) - Ko;
  float4 oy1 = gmod(floor(p1*K), 7.0)*K - Ko;
  float4 oz1 = floor(p1*K2)*Kz - Kzo; 
  float4 ox2 = frac(p2*K) - Ko;
  float4 oy2 = gmod(floor(p2*K), 7.0)*K - Ko;
  float4 oz2 = floor(p2*K2)*Kz - Kzo;
  float4 dx1 = Pfx + jitter*ox1;
  float4 dy1 = Pfy + jitter*oy1;
  float4 dz1 = Pf.z + jitter*oz1;
  float4 dx2 = Pfx + jitter*ox2;
  float4 dy2 = Pfy + jitter*oy2;
  float4 dz2 = Pf.z - 1.0 + jitter*oz2;
  float4 d1 = dx1*dx1 + dy1*dy1 + dz1*dz1; 
  float4 d2 = dx2*dx2 + dy2*dy2 + dz2*dz2; 
  float4 d = min(d1,d2); 
  d2 = max(d1,d2); 
  d.xy = (d.x < d.y) ? d.xy : d.yx; 
  d.xz = (d.x < d.z) ? d.xz : d.zx;
  d.xw = (d.x < d.w) ? d.xw : d.wx; 
  d.yzw = min(d.yzw, d2.yzw); 
  d.y = min(d.y, d.z); 
  d.y = min(d.y, d.w); 
  d.y = min(d.y, d2.x); 
  return sqrt(d.xy); 
}

void effect() {
PSInput pin;
  pin.position = (Frag.xy * 2.0 - resolution) / min(resolution.x, resolution.y);
  pin.mouse = v2(mouse.x * 2.0 - 1.0, -mouse.y * 2.0 + 1.0);
  pin.coord = Frag.xy;
  pin.uv = Frag.xy / resolution;
  PSOutput pout;
  pout.color = v3(0.0);
  pout.opacity = 1.0;
float w = 1.0 - dot(pin.position, pin.position) * lerp(100.0, 3.0, cRadius);
float2 uv = pin.position * lerp(48.0, 1.0, cScale);
float2 ip = floor(uv);
float2 v = cellular2x2x2(v3(uv, time/2.0));
float c = v.x; 
c -= (0.35 + 1.0*cDensity)*w;
c = smoothstep(0.0, max(0.1/c, 0.0), c);
c = lerp(0.0, 1.0, c);
pout.color = v3(1.0 - sqrt(max(c, 0.0)));
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
