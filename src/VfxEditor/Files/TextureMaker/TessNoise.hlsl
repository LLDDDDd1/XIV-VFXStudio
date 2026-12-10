uniform float cOffset;
float4 tessNoise(float2 p) {
  float4 base = v4(p, 0.0, 0.0);
  float4 rotation = v4(0.0, 0.0, 0.0, 0.0);
  float theta = frac(time*1.025);
  float phase = .55;
  float frequency = .49 * lerp(1.0, 1.2, cNoiseFrequency);
  float4 result;
  for (int i=0; i<16; i++) {
    base += rotation;
    rotation = frac(base.wxyz - base.zwxy + theta);
    rotation *= (1.0 - rotation);
    base *= frequency;
    base += base.wxyz * phase;
  }
  return rotation * 2.0;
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
float2 p = pin.uv - cOffset;
p *= pow(2.0, 13.0);
float4 a = tessNoise(p);
float4 n = v4(a.x+a.y+a.z+a.w) * .5;
pout.color = v3(n.xyz);
float graph = n.x;
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
