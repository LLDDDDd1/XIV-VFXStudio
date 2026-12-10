float fbm(float2 v, int octaves, float frequency, float amplitude) {
  const float2x2 m = m2( 0.00, 0.80, -0.80,  0.36 );
  float2 q = v;
  float f = 0.0;
  f  = 0.5000 * rpnoise(q, octaves, frequency, amplitude); q = mul(q, m)*2.01;
  f += 0.2500 * rpnoise(q, octaves, frequency, amplitude); q = mul(q, m)*2.02;
  f += 0.1250 * rpnoise(q, octaves, frequency, amplitude); q = mul(q, m)*2.03;
  f += 0.0625 * rpnoise(q, octaves, frequency, amplitude);
  f = f*1.2 + 0.5;
  return f;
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
float2 p = pin.uv - time*0.1;
float lum = fbm(p, cNoiseOctave, cNoiseFrequency * 128.0, cNoiseAmplitude);
pout.color = v3(lum);
float graph = fbm(p.xx, cNoiseOctave, cNoiseFrequency * 128.0, cNoiseAmplitude);
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
