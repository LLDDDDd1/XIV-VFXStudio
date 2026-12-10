uniform bool cToonEnable;
uniform float cToonDark;
uniform float cToonLight;
uniform float cSize;
uniform float cSpeed;
uniform float cPower;
uniform float cAngle;
uniform float cColor;
uniform float cNoiseSize;
uniform float cNoiseStrength;
uniform int cNoiseDepth;
static const float4 color = v4(2.0, 1.5, .5, 1.0);
float2 fade(float2 t) {
  return t*t*t*(t*(t*6.0-15.0)+10.0);
}
float cnoise(float2 P) {
  float4 Pi = floor(P.xyxy) + v4(0.0, 0.0, 1.0, 1.0);
  float4 Pf = frac(P.xyxy) - v4(0.0, 0.0, 1.0, 1.0);
  Pi = mod289(Pi);
  float4 ix = Pi.xzxz;
  float4 iy = Pi.yyww;
  float4 fx = Pf.xzxz;
  float4 fy = Pf.yyww;
  float4 i = permute(permute(ix)+iy);
  float4 gx = frac(i*(1.0/41.0))*2.0-1.0;
  float4 gy = abs(gx) - 0.5;
  float4 tx = floor(gx + 0.5);
  gx = gx - tx;
  float2 g00 = v2(gx.x, gy.x);
  float2 g10 = v2(gx.y, gy.y);
  float2 g01 = v2(gx.z, gy.z);
  float2 g11 = v2(gx.w, gy.w);
  float4 norm = taylorInvSqrt(v4(dot(g00,g00), dot(g01, g01), dot(g10, g10), dot(g11, g11)));
  g00 *= norm.x;
  g01 *= norm.y;
  g10 *= norm.z;
  g11 *= norm.w;
  float n00 = dot(g00, v2(fx.x, fy.x));
  float n10 = dot(g10, v2(fx.y, fy.y));
  float n01 = dot(g01, v2(fx.z, fy.z));
  float n11 = dot(g11, v2(fx.w, fy.w));
  float2 fade_xy = fade(Pf.xy);
  float2 n_x = lerp(v2(n00, n01), v2(n10, n11), fade_xy.x);
  float n_xy = lerp(n_x.x, n_x.y, fade_xy.y);
  return 2.3 * n_xy;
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
float2 position = v2((cAngle+1.)/2., 0.) * resolution.xy;
float xinc = clamp(gmod(time, 6.0)-3.0, -3.0, 3.0);
float yinc = clamp(gmod(-time, 6.0)+3.0, -3.0, 3.0);
float inc = -cAngle;
float xslope = (pin.coord.x - position.x);
float yslope = (pin.coord.y - position.y);
float slope = xslope/yslope;
float xdif = xinc/xslope;
float ydif = yinc/yslope;
float dist = distance(position, pin.coord.xy);
dist = abs(slope - inc) * .1 + dist/(10000.*cPower);
if ((inc > 0.0 && inc > 2.0) || (inc < 0.0 && inc < -2.0)) dist *= dist;
if ((xdif < 0.0 && ydif < 0.0) || (ydif < 0.0 && xdif > 0.0)) dist = 10.0;
float2 noisePosition = cNoiseSize * (pin.coord - position) / resolution.y - v2(xinc*cSpeed*time, yinc*cSpeed*time);
float noise_ = 0.0;
for (int i=0; i<10; i++) {
  if (i > cNoiseDepth) break;
  noise_ += cnoise(noisePosition * pow(2.0, float(i)));
}
float4 d = lerp(-(101.0-cSize) * dist, noise_, cNoiseStrength) + color;
float3 gray = v3(rgb2gray(d.xyz));
pout.color = lerp(gray, d.xyz, cColor);
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
