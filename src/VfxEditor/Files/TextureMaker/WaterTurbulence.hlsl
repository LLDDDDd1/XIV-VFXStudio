uniform bool cToonEnable;
uniform float cToonDark;
uniform float cToonLight;
uniform float cScale;
uniform float cIntensity;
#define MAX_ITER 2.0
float Turb(float2 p) {
    float2 i = p;
    float c = 0.0;
    float inten = cIntensity;
    float r = length(p + v2(sin(time), sin(time*0.433+2.))*3.);
    for (float n=0.0; n<MAX_ITER; n++) {
        float t = r-time * (1.0 - (1.9/(n+1.)));
        t = r-time/(n+.6);
        i -= p + v2(
            cos(t-i.x-r)+sin(t+i.y),
            sin(t-i.y)+cos(t+i.x)+r);
            c += 1./length(v2(sin(i.x+t)/inten, cos(i.y+t)/inten));
    }
    c /= float(MAX_ITER);
    c = clamp(c,-1.,1.);
    return c;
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
float2 p = pin.position * lerp(2.0,15.0,cScale);
float c = Turb(p);
pout.color = v3(c);
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
