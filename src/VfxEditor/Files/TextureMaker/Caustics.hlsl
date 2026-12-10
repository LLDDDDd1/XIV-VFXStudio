uniform bool cToonEnable;
uniform float cToonDark;
uniform float cToonLight;
uniform float cScale;
uniform float cSpeed;
uniform float cColor;

void effect() {
PSInput pin;
  pin.position = (Frag.xy * 2.0 - resolution) / min(resolution.x, resolution.y);
  pin.mouse = v2(mouse.x * 2.0 - 1.0, -mouse.y * 2.0 + 1.0);
  pin.coord = Frag.xy;
  pin.uv = Frag.xy / resolution;
  PSOutput pout;
  pout.color = v3(0.0);
  pout.opacity = 1.0;
float3x3 m = m3(-2,-1,2,3,-2,1,1,2,2);
float3 a = mul(m, v3(pin.coord/v2(100.0*cScale), time/(max(4.5-cSpeed,0.001))));
float3 b = mul(m, a) * .4;
float3 c = mul(m, b) * .3;
pout.color = v3(pow(min(
    min(length(.5-frac(a)), length(.5-frac(b))),
    length(.5-frac(c))),7.0) * 25.0);
pout.color += lerp(v3(.0), v3(.0,.35,.5), cColor);
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
