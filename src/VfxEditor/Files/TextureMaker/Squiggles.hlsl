uniform bool cToonEnable;
uniform float cToonDark;
uniform float cToonLight;
uniform float cDensity;
uniform float cSize;
uniform float cScale;
static const int numLayers = 16;
static const int wormLength = 8;
float squigglesRand(float3 pos) {
    float3 p = pos + v3(2.);
    float3 fp = frac(p*p.yzx*222.)+v3(2.);
    p.y *= p.z * fp.x;
    p.x *= p.y * fp.y;
    return frac(p.x*p.x);
}
float skewF(float n) {
    return (sqrt(n+1.0)-1.0)/n;
}
float unskewG(float n) {
    return (1.0/sqrt(n+1.0)-1.0)/n;
}
float2 smplxNoise2DDeriv(float2 x, float m, float2 g) {
    float2 dmdxy = min(dot(x,x)-v2(0.5), 0.0);
    dmdxy = 8.*x*dmdxy*dmdxy*dmdxy;
    return dmdxy*dot(x,g) + m*g;
}
float smplxNoise2D(float2 p, out float2 deriv, float randKey, float roffset) {
    float2 i0 = floor(p+v2(p.x+p.y)*skewF(2.0));
    float unskew = unskewG(2.0);
    float2 x0 = p-(i0+v2((i0.x+i0.y)*unskew));
    float2 ii1 = x0.x > x0.y ? v2(1.0,0.0) : v2(0.0,1.0);
    float2 ii2 = v2(1.0);
    float2 x1 = x0 - ii1 - v2(unskew);
    float2 x2 = x0 - ii2 - v2(2.0*unskew);
    float3 m = max(v3(0.5)-v3(dot(x0,x0), dot(x1,x1), dot(x2,x2)), 0.0);
    m = m*m;
    m = m*m;
    float r0 = 3.1416*2.0*squigglesRand(v3(gmod(i0, 16.0)/16.0, randKey));
    float r1 = 3.1416*2.0*squigglesRand(v3(gmod(i0+ii1, 16.0)/16.0, randKey));
    float r2 = 3.1416*2.0*squigglesRand(v3(gmod(i0+ii2, 16.0)/16.0, randKey));
    float randKey2 = randKey + 0.01;
    float spmin = 0.5;
    float sps = 2.0;
    float sp0 = spmin + sps*squigglesRand(v3(gmod(i0, 16.0)/16.0, randKey2));
    float sp1 = spmin + sps*squigglesRand(v3(gmod(i0+ii1, 16.0)/16.0, randKey2));
    float sp2 = spmin + sps*squigglesRand(v3(gmod(i0+ii2, 16.0)/16.0, randKey2));
    r0 += time*sp0 + roffset;
    r1 += time*sp1 + roffset;
    r2 += time*sp2 + roffset;
    float2 g0 = v2(cos(r0), sin(r0));
    float2 g1 = v2(cos(r1), sin(r1));
    float2 g2 = v2(cos(r2), sin(r2));
    deriv = smplxNoise2DDeriv(x0, m.x, g0);
    deriv += smplxNoise2DDeriv(x1, m.y, g1);
    deriv += smplxNoise2DDeriv(x2, m.z, g2);
    return dot(m*v3(dot(x0,g0), dot(x1,g1), dot(x2,g2)), v3(1.0));
}
float3 norm(float2 deriv) {
    deriv *= 2000.0;
    float3 tx = v3(1.0, 0.0, deriv.x);
    float3 ty = v3(0.0, 1.0, deriv.y);
    return normalize(cross(tx,ty));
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
float3 color = v3(0.0);
float s = 1.0;
for (int i=0; i<numLayers; ++i) {
    if (float(i)>=cDensity) break;
    float sn = 0.0;
    float y = 0.0;
    float2 deriv;
    float nx = smplxNoise2D(pin.position*s*lerp(10., 1., cScale), deriv, 0.1+1./s, 0.0);
    float ny = smplxNoise2D(pin.position*s*lerp(10., 1., cScale), deriv, 0.11+1./s, 0.0);
    for (int j=0; j<wormLength; ++j) {
        if (float(j)>=cSize) break;
        sn += smplxNoise2D(pin.position*s+v2(1./s,0.)+v2(nx,ny)*4., deriv, 0.2+1./s, y);
        color += v3(norm(deriv).z)/s;
        y += 0.1;
    }
    s *= 1.1;
}
color /= 4.;
float2 deriv;
float delay = smplxNoise2D(pin.position*s*1., deriv, 0.111, 0.);
pout.color = lerp(color, v3(1.0)-color, clamp(sin(time*0.25+pin.position.x*.5+delay*32.)*32., 0.0, 1.0));
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
