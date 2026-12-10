uniform float cIntensity;
uniform float cRadius;
uniform float cSize;
float noise_(float3 uv, float res) {
	const float3 s = v3(1e0, 1e2, 1e3);
	uv *= res;
	float3 uv0 = floor(gmod(uv, res))*s;
	float3 uv1 = floor(gmod(uv+1., res))*s;
	float3 f = frac(uv); 
	f = f*f*(3.0-2.0*f);
	float4 v = v4(uv0.x+uv0.y+uv0.z, uv1.x+uv0.y+uv0.z,
	              uv0.x+uv1.y+uv0.z, uv1.x+uv1.y+uv0.z);
	float4 r = frac(sin(v*1e-1)*1e3);
	float r0 = lerp(lerp(r.x, r.y, f.x), lerp(r.z, r.w, f.x), f.y);
	r = frac(sin((v + uv1.z - uv0.z)*1e-1)*1e3);
	float r1 = lerp(lerp(r.x, r.y, f.x), lerp(r.z, r.w, f.x), f.y);
	return lerp(r0, r1, f.z)*2.-1.;
}
float3 burn(float2 p, float size) {
  float c1 = size * 4.0 - 3.0 * length(2.5 * p);
  float3 coord = v3(gatan(p.x, p.y) / PI2 + 0.5, length(p) * 0.4, 0.5);
  for (int i=0; i<=3; i++) {
    float power = exp2(float(i));
    c1 += 0.2 * (1.5 / power) * noise_(coord + v3(0.0, -time*0.05, -time*0.01), power*16.0);
  }
  c1 *= cIntensity;
  return v3(c1);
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
if (length(pin.position) < cRadius) {
  pout.color = v3(0.0);
} else {
  pout.color = burn(pin.position, cSize);
}
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
