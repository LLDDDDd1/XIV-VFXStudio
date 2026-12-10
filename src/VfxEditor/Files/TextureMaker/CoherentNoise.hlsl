uniform float cNoiseLacunarity;
uniform float cGradientNoise;
uniform float cValueNoise;
uniform float cVoronoiNoise;
uniform float cVoronoiCell;
uniform float cSimplexNoise;
uniform float cRepeat;
uniform float cTurbulence;
uniform float cRidge;
uniform float cRidgeOffset;
uniform float cScaleShift;
uniform float cPowerExponent;
uniform float cBias;
uniform float cGain;
uniform float cThreshold;
uniform float cInvert;
float2 coherentModulo(float2 x, float period) {
    if (period > 0.0) {
        return gmod(x, period);
    }
    return x;
}
float3 coherentModulo(float3 x, float period) {
    if (period > 0.0) {
        return gmod(x, period);
    }
    return x;
}
float coherentRidge(float h, float offset) {
    h = abs(h);      
    h = offset - h;  
    h = h * h;       
    return h;
}
float coherentBias(float x, float bias) {
    if (bias <= -1.) {
        return x;
    }
    bias = bias / (1. + bias);
    return (1. + x) / (1. - bias * (1. - x) * 0.5) - 1.;
}
float coherentGainFunc(float x, float gain) {
    return x * (1. + gain) / (1. + gain - (1. - x) * 2. * gain);
}
float coherentGain(float x, float gain) {
    if (x < 0.0) {
        return -coherentGainFunc(-x, gain);
    } else {
        return coherentGainFunc(x, gain);
    }
}
float coherentPerlinNoise(float2 st, float period) {
    float2 i = floor(st);
    float2 f = frac(st);
    float2 u = smoothstep(0.0, 1.0, f);
    const float2 off = v2(0, 1);
    float2 a = random2(coherentModulo(i + off.xx, period));
    float2 b = random2(coherentModulo(i + off.yx, period));
    float2 c = random2(coherentModulo(i + off.xy, period));
    float2 d = random2(coherentModulo(i + off.yy, period));
    return lerp(lerp(dot(a, f - off.xx), dot(b, f - off.yx), u.x),
               lerp(dot(c, f - off.xy), dot(d, f - off.yy), u.x), u.y);
}
float coherentPerlinNoise(float3 st, float period) {
    float3 i = floor(st);
    float3 f = frac(st);
    float3 u = smoothstep(0.0, 1.0, f);
    const float3 off = v3(0, 1, 0);
    float3 a1 = random3(coherentModulo(i + off.xxx, period));
    float3 a2 = random3(coherentModulo(i + off.yxx, period));
    float3 b1 = random3(coherentModulo(i + off.xyx, period));
    float3 b2 = random3(coherentModulo(i + off.yyx, period));
    float3 c1 = random3(coherentModulo(i + off.xxy, period));
    float3 c2 = random3(coherentModulo(i + off.yxy, period));
    float3 d1 = random3(coherentModulo(i + off.xyy, period));
    float3 d2 = random3(coherentModulo(i + off.yyy, period));
    return lerp(bimix(dot(a1, f - off.xxx), dot(a2, f - off.yxx), dot(b1, f - off.xyx),
                     dot(b2, f - off.yyx), u.x, u.y),
               bimix(dot(c1, f - off.xxy), dot(c2, f - off.yxy), dot(d1, f - off.xyy),
                     dot(d2, f - off.yyy), u.x, u.y),
               u.z);
}
float coherentValueNoise(float3 st, float period) {
    float3 i = floor(st);
    float3 f = frac(st);
    const float2 off = v2(0, 1);
    float a1 = random1(coherentModulo(i + off.xxx, period));
    float a2 = random1(coherentModulo(i + off.yxx, period));
    float b1 = random1(coherentModulo(i + off.xyx, period));
    float b2 = random1(coherentModulo(i + off.yyx, period));
    float c1 = random1(coherentModulo(i + off.xxy, period));
    float c2 = random1(coherentModulo(i + off.yxy, period));
    float d1 = random1(coherentModulo(i + off.xyy, period));
    float d2 = random1(coherentModulo(i + off.yyy, period));
    float3 u = smoothstep(0.0, 1.0, f);
    return lerp(bimix(a1, a2, b1, b2, u.x, u.y), bimix(c1, c2, d1, d2, u.x, u.y), u.z);
}
float coherentVoronoiNoise(float3 st, float cell, float period) {
    float2 i = floor(st.xy);
    float2 f = frac(st.xy);
    float m_dist = 10.;
    float2 m_point;
    for (int y = -1; y <= 1; y++) {
        for (int x = -1; x <= 1; x++) {
            float2 neighbor = v2(float(x), float(y));
            float2 point_ = hash2(coherentModulo(i + neighbor, period));
            point_ = 0.5 + 0.5 * sin(st.z + 6.2831 * point_);
            float2 diff = neighbor + point_ - f;
            float dist = length(diff);
            if (dist < m_dist) {
                m_dist = dist;
                m_point = point_;
            }
        }
    }
    float n = lerp(m_dist, dot(m_point, v2(.3, .6)), cell);
    return scaleShift(n, 2.0, -1.0);
}
float2 coherentGrad2(float2 p, float rot) {
    float u = permute(permute(p.x) + p.y) * 0.0243902439 + rot; 
    u = frac(u) * 6.28318530718;
    return v2(cos(u), sin(u));
}
float coherentSimplexNoise(float3 st, float period) {
    const float2 off = v2(0, 1);
    st.y += 0.001;
    float2 uv = v2(st.x + st.y*0.5, st.y);
    float2 i = floor(uv);
    float2 f = frac(uv);
    float2 i1 = (f.x > f.y) ? off.yx : off.xy;
    float2 p0 = v2(i.x - i.y * 0.5, i.y);
    float2 p1 = v2(p0.x + i1.x - i1.y * 0.5, p0.y + i1.y);
    float2 p2 = v2(p0.x + 0.5, p0.y + 1.0);
    i1 = i + i1;
    float2 i2 = i + off.yy;
    float2 d0 = st.xy - p0;
    float2 d1 = st.xy - p1;
    float2 d2 = st.xy - p2;
    float3 xw = coherentModulo(v3(p0.x, p1.x, p2.x), period);
    float3 yw = coherentModulo(v3(p0.y, p1.y, p2.y), period);
    float3 iuw = xw + 0.5 * yw;
    float3 ivw = yw;
    float2 g0 = coherentGrad2(v2(iuw.x, ivw.x), st.z);
    float2 g1 = coherentGrad2(v2(iuw.y, ivw.y), st.z);
    float2 g2 = coherentGrad2(v2(iuw.z, ivw.z), st.z);
    float3 w = v3(dot(g0,d0), dot(g1,d1), dot(g2,d2));
    float3 t = 0.8 - v3(dot(d0,d0), dot(d1,d1), dot(d2,d2));
#if 0 
    float3 dtdx = -2.0 * v3(d0.x, d1.x, d2.x);
    float3 dtdy = -2.0 * v3(d0.y, d1.y, d2.y);
    if (t.x < 0.0) {
        dtdx.x = dtdy.x = 0.0;
        t.x = 0.0;
    }
    if (t.y < 0.0) {
        dtdx.y = dtdy.y = 0.0;
        t.y = 0.0;
    }
    if (t.z < 0.0) {
        dtdx.z = dtdy.z = 0.0;
        t.z = 0.0;
    }
#else
    t = max(t, 0.0);
#endif
    float3 t2 = t*t;
    float3 t4 = t2*t2;
    float3 t3 = t2*t;
    float n = dot(t4, w);
#if 0 
    float2 dt0 = v2(dtdx.x, dtdy.x) * 4.0 * t3.x;
    float2 dn0 = t4.x * g0 + dt0 * w.x;
    float2 dt1 = v2(dtdx.y, dtdy.y) * 4.0 * t3.y;
    float2 dn1 = t4.y * g1 + dt1 * w.y;
    float2 dt2 = v2(dtdx.z, dtdy.z) * 4.0 * t3.z;
    float2 dn2 = t4.z * g2 + dt2 * w.z;
    return 11.0 * v3(n, dn0 + dn1, d2);
#else
    return 11.0 * n;
#endif
}
float2 coherentTurbulent(float2 st, float period, float strength) {
    const float2 c = v2(1.0, 0.0);
    const float2x2 m = m2(0.00, 0.80, -0.80, 0.36);
    float dx = coherentPerlinNoise(st+c.xy, period);
    float dy = coherentPerlinNoise(st+c.yx, period);
    float2 displacement = mul(m, v2(dx,dy)) * strength;
    return st+displacement;
}
float coherentNoiseFunc(float3 st, float period) {
    float n = 0.0;
    n += coherentPerlinNoise(st, period) * cGradientNoise;
    n += coherentValueNoise(st, period) * cValueNoise;
    n += coherentVoronoiNoise(st, cVoronoiCell, period) * cVoronoiNoise;
    n += coherentSimplexNoise(st, period) * cSimplexNoise;
    return n / max(cGradientNoise+cValueNoise+cVoronoiNoise+cSimplexNoise,0.001);
}
float coherentNoise(float3 st, float period) {
    float amplitude = cNoiseAmplitude;
    float frequency = 1.0;
    float value = 0.0;
    float turbulence = 2.0;
    for (int i = 0; i < NOISE_OCTAVE_MAX; i++) {
        if (i >= cNoiseOctave) break;
        float3 p = frequency * st;
        p.xy = lerp(p.xy, coherentTurbulent(p.xy, period, turbulence), cTurbulence);
        float t = coherentNoiseFunc(p, period);
        t = lerp(t, coherentRidge(t, cRidgeOffset), cRidge);
        value += amplitude * t;
        frequency *= cNoiseLacunarity;
        amplitude *= cNoisePersistence;
        period *= cNoiseLacunarity;
        turbulence += 0.01;
    }
    return value;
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
float2 p = pin.uv * cNoiseFrequency;
float period = cNoiseFrequency / max(cRepeat, 1.0);
float n = coherentNoise(v3(p, time), period);
n = lerp(n, scaleShift(n, 0.5, 0.5), cScaleShift);
n = coherentBias(n, cBias);
n = coherentGain(n, cGain);
n = pow(abs(n), cPowerExponent) * sign(n);
n = lerp(0.0, n, step(cThreshold, abs(n)));
n = lerp(n, 1.0 - min(max(n,0.0),1.0), cInvert);
pout.color = v3(n);
float graph = n;
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
