uniform float cScale;
float fbm2Rand(float2 n) {
  return frac(cos(dot(n, v2(12.9898, 4.1414))) * 43758.5453);
}
float fbm2Noise(float2 n) {
  const float2 d = v2(0.0, 1.0);
  float2 b = floor(n);
  float2 f = smoothstep(v2(0.0), v2(1.0), frac(n));
  return lerp(lerp(fbm2Rand(b), fbm2Rand(b + d.yx), f.x), lerp(fbm2Rand(b + d.xy), fbm2Rand(b + d.yy), f.x), f.y);
}
float fbm2(float2 n) {
  float total = 0.0;
  float amplitude = 1.0;
  for (int i=0; i<8; i++) {
    if (i >= cNoiseOctave) break;
    total += fbm2Noise(n) * amplitude;
    n += n * cNoiseFrequency;
    amplitude *= cNoiseAmplitude;
  }
  return total;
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
float2 speed = v2(2.0, 1.0);
float2 p = pin.uv * cScale * 50.0 - time*0.2;
float q = fbm2(p);
float2 r = v2(fbm2(p + q + time * speed.x - p.x - p.y), fbm2(p + q - time * speed.y));
pout.color = v3(fbm2(r));
float graph = q;
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
