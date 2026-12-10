uniform float cRadialMask;
float radialMask(in float2 uv) {
    float2 p = abs(frac(uv) - v2(0.5)) * 2.0;
    return max(1.0-dot(p,p), 0.0001);
}
float linearMask(in float2 uv) {
    float2 p = abs(frac(uv) - v2(0.5));
    return max((0.5-max(p.x,p.y)) / 0.5, 0.0001);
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
float4 c1 = SAMPLE(tDiffuse, pin.uv);
float4 c2 = SAMPLE(tDiffuse, pin.uv+v2(0.5));
float a1 = radialMask(pin.uv);
float rm2 = radialMask(pin.uv+v2(0.5));
float lm2 = linearMask(pin.uv+v2(0.5));
float a2 = lerp(lm2, rm2, cRadialMask);
float a = a1+a2;
float r = a1*c1.r/a + a2*c2.r/a;
float g = a1*c1.g/a + a2*c2.g/a;
float b = a1*c1.b/a + a2*c2.b/a;
pout.color = v3(r,g,b);
Out = v4(pout.color, pout.opacity);
}
