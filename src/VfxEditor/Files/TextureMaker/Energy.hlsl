uniform bool cToonEnable;
uniform float cToonDark;
uniform float cToonLight;
uniform float cPower;
uniform float cDensity;
uniform float cThickness;
uniform float cScale;
uniform float cFrequency;
uniform float cColor;
#define TAU 6.2831853
float hlx(float3 p) {
  float m = TAU/lerp(1.0, 5.0, cPower);
  float t = time;
  float a = gmod(gatan(p.y, p.x) - p.z*lerp(0.5,1.5,cFrequency)+t, m) - 0.5*m;
  float l = length(p.xy);
  float r = 0.1 + 0.2 * (sin(abs(p.z*4.0) + t*4.0) * 0.5 + 0.5);
  return length(v2(a*l,length(p.xy) - (0.5+abs(p.z)*2.0)*(1.0 + sin(abs(p.z)-t*10.0)*0.5+0.5)*0.2))-r;
}
float3 hsv(float3 c) {
  float4 k = v4(1.0, 2.0/3.0, 1.0/3.0, 3.0);
  float3 p = abs(frac(c.xxx+k.xyz)*6.0-k.www);
  return c.z * lerp(k.xxx, clamp(p-k.xxx, 0.0, 1.0), c.y);
}
float map(float3 p) {
  p.xy = mul(rotate2d(time*0.3 + length(p)*0.05), p.xy);
  p.yz = mul(rotate2d(time*0.5), p.yz);
  p.xz = mul(rotate2d(time*0.7), p.xz);
  float d = min(min(hlx(p.xyz), hlx(p.yzx)), hlx(p.zxy))*(1.0 + sin(length(p*1.0)-time*4.0)*0.8);
  float3 n = normalize(sign(p));
  float d2 = max(length(max(abs(p)-v3(1.0), 0.0)), dot(p,n)-2.3);
  return d;
}
float st(float x, float m) { return floor(x*m)/m; }

void effect() {
PSInput pin;
  pin.position = (Frag.xy * 2.0 - resolution) / min(resolution.x, resolution.y);
  pin.mouse = v2(mouse.x * 2.0 - 1.0, -mouse.y * 2.0 + 1.0);
  pin.coord = Frag.xy;
  pin.uv = Frag.xy / resolution;
  PSOutput pout;
  pout.color = v3(0.0);
  pout.opacity = 1.0;
float2 uv = pin.position;
float3 ro = v3(uv, sin(time)*2.0-lerp(100.0, 20.0, cScale));
float3 rd = v3(uv, 1.0);
float3 mp = ro;
float shade = 0.0;
const float4 shadow = v4(0.3);
float t = time;
float cnt = 0.0;
for (int i=0; i<50; ++i) {
  float md = map(mp);
  if (md < 0.0001) {
    break;
  }
  mp += rd*md*lerp(2.0, 0.25, cDensity);
  cnt += 1.0;
}
if (length(mp) > lerp(10.0, 20.0, cThickness)) {
  pout.color = v3(0.0);
} else {
  float r = cnt/50.0;
  float3 col = v3(hsv(v3(st(length(mp)*0.01-time*0.2,6.0), 0.8, 1.0)));
  col *= 1.0 - r*(1.0-r)*-1.0;
  col *= length(mp-ro)*0.02;
  col = 1.0 - col;
  float gray = rgb2gray(col);
  pout.color = lerp(v3(gray), col, cColor);
}
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
