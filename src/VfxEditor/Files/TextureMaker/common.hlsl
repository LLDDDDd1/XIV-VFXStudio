// Written by tools/texture-maker from EffectTextureMaker (https://github.com/mebiusbox/pixy.js, MIT, (c) 2017 mebiusbox software).
static float4 Frag, Out;
SamplerState Wrap : register(s0);
#define SAMPLE(t, uv) t.Sample(Wrap, (uv) * float2(1, -1))
#define gmod(x, y) ((x) - (y) * floor((x) / (y)))
float2 v2(float a) { return a.xx; } float2 v2(float a, float b) { return float2(a, b); } float2 v2(float2 a) { return a; } float2 v2(float3 a) { return a.xy; } float2 v2(float4 a) { return a.xy; }
float3 v3(float a) { return a.xxx; } float3 v3(float a, float b, float c) { return float3(a, b, c); } float3 v3(float2 a, float b) { return float3(a, b); } float3 v3(float a, float2 b) { return float3(a, b); } float3 v3(float3 a) { return a; } float3 v3(float4 a) { return a.xyz; }
float4 v4(float a) { return a.xxxx; } float4 v4(float a, float b, float c, float d) { return float4(a, b, c, d); } float4 v4(float3 a, float b) { return float4(a, b); } float4 v4(float a, float3 b) { return float4(a, b); } float4 v4(float2 a, float2 b) { return float4(a, b); }
float4 v4(float2 a, float b, float c) { return float4(a, b, c); } float4 v4(float a, float2 b, float c) { return float4(a, b, c); } float4 v4(float a, float b, float2 c) { return float4(a, b, c); } float4 v4(float4 a) { return a; }
int2 i2(int a, int b) { return int2(a, b); } int2 i2(float2 a) { return int2(a); } int3 i3(int a, int b, int c) { return int3(a, b, c); }
float2x2 m2(float a, float b, float c, float d) { return float2x2(a, b, c, d); } float2x2 m2(float2 a, float2 b) { return float2x2(a, b); } float2x2 m2(float2 a, float b, float c) { return float2x2(a, b, c); } float2x2 m2(float4 a) { return float2x2(a); }
float3x3 m3(float3 a, float3 b, float3 c) { return float3x3(a, b, c); } float3x3 m3(float a) { return float3x3(a, 0, 0, 0, a, 0, 0, 0, a); }
float3x3 m3(float a, float b, float c, float d, float e, float f, float g, float h, float i) { return float3x3(a, b, c, d, e, f, g, h, i); }
float gatan(float a) { return atan(a); } float2 gatan(float2 a) { return atan(a); } float gatan(float y, float x) { return atan2(y, x); } float2 gatan(float2 y, float2 x) { return atan2(y, x); }
// Stands in for the one picture a generator (Grunge) loads.
float spot(float2 p) { return frac(sin(dot(gmod(p, 64), float2(12.9898, 78.233))) * 43758.5453); }
float soft(float2 p) { float2 i = floor(p), f = frac(p); f = f * f * (3 - 2 * f); return lerp(lerp(spot(i), spot(i + float2(1, 0)), f.x), lerp(spot(i + float2(0, 1)), spot(i + 1), f.x), f.y); }
float4 stain(float2 p) { p *= 64; return float4((soft(p / 8) * 0.4 + soft(p / 4) * 0.3 + soft(p) * 0.3).xxx, 1); }
#define PI 3.14159265359
#define PI2 6.28318530718
#define INV_PI 0.31830988618
#define INV_PI2 0.15915494
#define LOG2 1.442695
#define EPSILON 1e-6
#define whiteCompliment(a) (1.0 - saturate(a))
float pow2(in float x) { return x*x; }
float pow3(in float x) { return x*x*x; }
float pow4(in float x) { float x2 = x*x; return x2*x2; }
float pow5(in float x) { float x2 = x*x; return x2*x2*x; }
float averate(in float3 color) { return dot(color, v3(0.3333)); }
float2x2 rotate2d(float angle) {
  return m2(cos(angle), -sin(angle), sin(angle), cos(angle));
}
struct PSInput {
  float2 position;
  float2 mouse;
  float2 coord;
  float2 uv;
};
struct PSOutput {
  float3 color;
  float opacity;
};
float rgb2gray(float3 c) {
  return dot(c, v3(0.3, 0.59, 0.11));
}
float rgb2l(float3 c) {
  float fmin = min(min(c.r, c.g), c.b);
  float fmax = max(max(c.r, c.g), c.b);
  return (fmax + fmin) * 0.5; 
}
float3 rgb2hsl(float3 c) {
  float3 hsl;
  float fmin = min(min(c.r, c.g), c.b);
  float fmax = max(max(c.r, c.g), c.b);
  float delta = fmax - fmin;
  hsl.z = (fmax + fmin) * 0.5; 
  if (delta == 0.0) {  
    hsl.x = 0.0; 
    hsl.y = 0.0; 
  } else { 
    if (hsl.z < 0.5) {
      hsl.y = delta / (fmax + fmin); 
    } else {
      hsl.y = delta / (2.0 - fmax - fmin); 
    }
    float deltaR = (((fmax - c.r) / 6.0) + (delta / 2.0)) / delta;
    float deltaG = (((fmax - c.g) / 6.0) + (delta / 2.0)) / delta;
    float deltaB = (((fmax - c.b) / 6.0) + (delta / 2.0)) / delta;
    if (c.r == fmax) {
      hsl.x = deltaB - deltaG; 
    } else if (c.g == fmax) {
      hsl.x = (1.0 / 3.0) + deltaR - deltaB; 
    } else if (c.b == fmax) {
      hsl.x = (2.0 / 3.0) + deltaG - deltaR; 
    }
    if (hsl.x < 0.0) {
      hsl.x += 1.0; 
    } else if (hsl.x > 1.0) {
      hsl.x -= 1.0; 
    }
  }
  return hsl;
}
float hue2rgb(float f1, float f2, float hue) {
  if (hue < 0.0) {
    hue += 1.0;
  } else if (hue > 1.0) {
    hue -= 1.0;
  }
  float res;
  if ((6.0*hue) < 1.0) {
    res = f1 + (f2-f1) * 6.0 * hue;
  } else if ((2.0 * hue) < 1.0) {
    res = f2;
  } else if ((3.0 * hue) < 2.0) {
    res = f1 + (f2-f1) * ((2.0/3.0) - hue) * 6.0;
  } else {
    res = f1;
  }
  return res;
}
float3 hsl2rgb(float3 hsl) {
  float3 rgb;
  if (hsl.y == 0.0) {
    rgb = v3(hsl.z); 
  } else {
    float f2;
    if (hsl.z < 0.5) {
      f2 = hsl.z * (1.0 + hsl.y);
    } else {
      f2 = (hsl.z + hsl.y) - (hsl.y * hsl.z);
    }
    float f1 = 2.0 * hsl.z - f2;
    rgb.r = hue2rgb(f1, f2, hsl.x + (1.0/3.0));
    rgb.g = hue2rgb(f1, f2, hsl.x);
    rgb.b = hue2rgb(f1, f2, hsl.x - (1.0/3.0));
  }
  return rgb;
}
float3 hsv2rgb(float3 c) {
  float4 K = v4(1.0, 2.0 / 3.0, 1.0 / 3.0, 3.0);
  float3 p = abs(frac(c.xxx + K.xyz) * 6.0 - K.www);
  return c.z * lerp(K.xxx, clamp(p - K.xxx, 0.0, 1.0), c.y);
}
float3 hueGradient(float t) {
  float3 p = abs(frac(t+v3(1.0,2.0/3.0,1.0/3.0))*6.0 - 3.0);
  return clamp(p-1.0, 0.0, 1.0);
}
float3 techGradient(float t) {
  return pow(v3(t+0.01), v3(120.0, 10.0, 180.0));
}
float3 fireGradient(float t) {
  return max(pow(v3(min(t*1.02,1.0)), v3(1.7,25.0,100.0)),
             v3(0.06 * pow(max(1.0 - abs(t-0.35), 0.0), 5.0)));
}
float3 desertGradient(float t) {
  float s = sqrt(clamp(1.0 - (t - 0.4) / 0.6, 0.0, 1.0));
  float3 sky = sqrt(lerp(v3(1, 1, 1), v3(0, 0.8, 1.0), smoothstep(0.4, 0.9, t)) * v3(s, s, 1.0));
  float3 land = lerp(v3(0.7, 0.3, 0.0), v3(0.85, 0.75 + max(0.8 - t * 20.0, 0.0), 0.5), pow2(t / 0.4));
  return clamp((t > 0.4) ? sky : land, 0.0, 1.0) * clamp(1.5 * (1.0 - abs(t - 0.4)), 0.0, 1.0);
}
float3 electricGradient(float t) {
  return clamp( v3(t * 8.0 - 6.3, pow2(smoothstep(0.6, 0.9, t)), pow(t, 3.0) * 1.7), 0.0, 1.0);
}
float3 neonGradient(float t) {
  return clamp(v3(t * 1.3 + 0.1, pow2(abs(0.43 - t) * 1.7), (1.0 - t) * 1.7), 0.0, 1.0);
}
float3 heatmapGradient(float t) {
  return clamp((pow(t, 1.5) * 0.8 + 0.2) * v3(smoothstep(0.0, 0.35, t) + t * 0.5, smoothstep(0.5, 1.0, t), max(1.0 - t * 1.7, t * 7.0 - 6.0)), 0.0, 1.0);
}
float3 rainbowGradient(float t) {
  float3 c = 1.0 - pow(abs(v3(t) - v3(0.65, 0.5, 0.2)) * v3(3.0, 3.0, 5.0), v3(1.5, 1.3, 1.7));
  c.r = max((0.15 - pow2(abs(t - 0.04) * 5.0)), c.r);
  c.g = (t < 0.5) ? smoothstep(0.04, 0.45, t) : c.g;
  return clamp(c, 0.0, 1.0);
}
float3 brightnessGradient(float t) {
  return v3(t * t);
}
float3 grayscaleGradient(float t) {
  return v3(t);
}
float3 stripeGradient(float t) {
  return v3(gmod(floor(t * 32.0), 2.0) * 0.2 + 0.8);
}
float3 ansiGradient(float t) {
  return gmod(floor(t * v3(8.0, 4.0, 2.0)), 2.0);
}
#define NOISE_OCTAVE_MAX 10
uniform int cNoiseOctave;
uniform float cNoiseFrequency;
uniform float cNoiseAmplitude;
uniform float cNoisePersistence;
uniform bool cNoiseGraphEnable;
float rand(float x) {
  return frac(sin(x) * 4358.5453123);
}
float rand3(float n) {
  return frac(cos(n*89.42) * 343.32);
}
float rand(float2 p) {
  return frac(sin(dot(p, v2(12.9898,78.233))) * 43758.5453);
}
 float rand2(in float2 uv) {
  const  float a = 12.9898, b = 78.233, c = 43758.5453;
   float dt = dot(uv.xy, v2(a,b)), sn = gmod(dt, PI);
  return frac(sin(sn) * c);
}
float cosine(float a, float b, float x) {
  float f = (1.0 - cos(x * PI)) * 0.5;
  return a * (1.0 - f) + b * f;
}
float bicosine(float tl, float tr, float bl, float br, float x, float y) {
  return cosine(cosine(tl,tr,x), cosine(bl,br,x), y);
}
float linear_(float a, float b, float t) {
  return a + (b-a)*t;
}
float bilinear(float tl, float tr, float bl, float br, float x, float y) {
  return linear_(linear_(tl,tr,x), linear_(bl,br,x), y);
}
float cubic(float a, float b, float x) {
  float f = x*x*(3.0 - 2.0*x); 
  return a * (1.0 - f) + b * f;
}
float bicubic(float tl, float tr, float bl, float br, float x, float y) {
  return cubic(cubic(tl,tr,x), cubic(bl,br,x), y);
}
float quintic(float a, float b, float x) {
  float f = x*x*x*(x*(x*6.0 - 15.0)+10.0); 
  return a * (1.0 - f) + b * f;
}
float biquintic(float tl, float tr, float bl, float br, float x, float y) {
  return quintic(quintic(tl,tr,x), quintic(bl,br,x), y);
}
float bimix(float tl, float tr, float bl, float br, float x, float y) {
  return lerp(lerp(tl,tr,x), lerp(bl,br,x), y);
}
float2 vrand(float2 p) {
  p = v2(dot(p,v2(127.1,311.7)), dot(p,v2(269.5,183.3)));
  return -1.0 + 2.0 * frac(sin(p)*43758.5453123);
}
float vnoise(float2 p) {
  float2 i = floor(p);
  float2 f = frac(p);
  float2 u = f*f*(3.0-2.0*f);
  return lerp(lerp(dot(vrand(i+v2(0.0,0.0)), f-v2(0.0,0.0)),
                 dot(vrand(i+v2(1.0,0.0)), f-v2(1.0,0.0)), u.x),
             lerp(dot(vrand(i+v2(0.0,1.0)), f-v2(0.0,1.0)),
                 dot(vrand(i+v2(1.0,1.0)), f-v2(1.0,1.0)), u.x), u.y);
}
float plerp(float2 p) {
  float2 i = floor(p);
  float2 f = frac(p);
  return bicosine(rand(i+v2(0.0,0.0)),
                  rand(i+v2(1.0,0.0)),
                  rand(i+v2(0.0,1.0)),
                  rand(i+v2(1.0,1.0)), f.x, f.y);
}
float pnoise(float2 p) {
  float t = 0.0;
  for (int i=0; i<NOISE_OCTAVE_MAX; i++) {
    if (i >= cNoiseOctave) break;
    float freq = pow(2.0, float(i));
    float amp = pow(cNoisePersistence, float(cNoiseOctave - i));
    t += plerp(v2(p.x / freq, p.y / freq)) * amp;
  }
  return t;
}
float pnoise(float2 p, int octave, float frequency, float persistence) {
  float t = 0.0;
  float maxAmplitude = EPSILON;
  float amplitude = 1.0;
  for (int i=0; i<NOISE_OCTAVE_MAX; i++) {
    if (i >= octave) break;
    t += plerp(p * frequency) * amplitude;
    frequency *= 2.0;
    maxAmplitude += amplitude;
    amplitude *= persistence;
  }
  return t / maxAmplitude;
}
float rpnoise(float2 p, int octave, float frequency, float persistence) {
  float t = 0.0;
  float maxAmplitude = EPSILON;
  float amplitude = 1.0;
  for (int i=0; i<NOISE_OCTAVE_MAX; i++) {
    if (i >= octave) break;
    t += ((1.0 - abs(plerp(p * frequency))) * 2.0 - 1.0) * amplitude;
    frequency *= 2.0;
    maxAmplitude += amplitude;
    amplitude *= persistence;
  }
  return t / maxAmplitude;
}
float psnoise(float2 p, float2 q, float2 r) {
  return pnoise(v2(p.x,       p.y      )) *        q.x  *        q.y +
         pnoise(v2(p.x,       p.y + r.y)) *        q.x  * (1.0 - q.y) +
         pnoise(v2(p.x + r.x, p.y      )) * (1.0 - q.x) *        q.y +
         pnoise(v2(p.x + r.x, p.y + r.y)) * (1.0 - q.x) * (1.0 - q.y);
}
float prng(in float2 seed) {
  seed = frac(seed * v2(5.3983, 5.4427));
  seed += dot(seed.yx, seed.xy + v2(21.5351, 14.3137));
  return frac(seed.x * seed.y * 95.4337);
}
float iqhash2(float2 p) {
  float2 q = v2(dot(p, v2(127.1,311.7)), dot(p, v2(269.5,183.3)));
  return abs(frac(sin(q.x*q.y)*43758.5453123)-0.5)*2.0;
}
float2 iqhash2vec(float2 p) {
  float2 q = v2(dot(p, v2(127.1,311.7)), dot(p, v2(269.5,183.3)));
  return -1.0 + 2.0 * frac(sin(q)*43758.5453123);
}
float3 iqhash3( float2 p ) {
  float3 q = v3(dot(p,v2(127.1,311.7)), 
                dot(p,v2(269.5,183.3)), 
                dot(p,v2(419.2,371.9)) );
  return frac(sin(q)*43758.5453);
}
float iqnoise( in float2 x, float u, float v ) {
  float2 p = floor(x);
  float2 f = frac(x);
  float k = 1.0+63.0*pow(1.0-v,4.0);
  float va = 0.0;
  float wt = 0.0;
  for( int j=-2; j<=2; j++ ) {
    for( int i=-2; i<=2; i++ ) {
      float2 g = v2( float(i),float(j) );
      float3 o = iqhash3( p + g )*v3(u,u,1.0);
      float2 r = g - f + o.xy;
      float d = dot(r,r);
      float ww = pow( 1.0-smoothstep(0.0,1.414,sqrt(d)), k );
      va += o.z*ww;
      wt += ww;
    }
  }
  return va/wt;
}
static const float2x2 iqfbmM = m2(0.8,-0.6,0.6,0.8);
float iqfbm( in float2 p ) {
  float f = 0.0;
  f += 0.5000*pnoise( p ); p = mul(p, iqfbmM)*2.02;
  f += 0.2500*pnoise( p ); p = mul(p, iqfbmM)*2.03;
  f += 0.1250*pnoise( p ); p = mul(p, iqfbmM)*2.01;
  f += 0.0625*pnoise( p );
  return f/0.9375;
}
float mod289(float x) {
  return x - floor(x * (1.0 / 289.0)) * 289.0;
}
float2 mod289(float2 x) {
  return x - floor(x * (1.0 / 289.0)) * 289.0;
}
float3 mod289(float3 x) {
  return x - floor(x * (1.0 / 289.0)) * 289.0;
}
float4 mod289(float4 x) {
  return x - floor(x * (1.0 / 289.0)) * 289.0;
}
float permute(in float x) {
  return mod289(((x*34.0)+1.0)*x);
}
float2 permute(in float2 x) {
  return mod289(((x*34.0)+1.0)*x);
}
float3 permute(in float3 x) {
  return mod289(((x*34.0)+1.0)*x);
}
float4 permute(in float4 x) {
  return mod289(((x*34.0)+1.0)*x);
}
float4 taylorInvSqrt(in float4 r) {
  return 1.79284291400159 - 0.85373472095314 * r;
}
float snoise(in float2 v) {
  const float4 C = v4(0.211324865405187, 
                      0.366025403784439, 
                     -0.577350269189626, 
                      0.024390243902439); 
  float2 i = floor(v + dot(v, C.yy) );
  float2 x0 = v - i + dot(i, C.xx);
  float2 i1;
  i1 = (x0.x > x0.y) ? v2(1.0, 0.0) : v2(0.0, 1.0);
  float4 x12 = x0.xyxy + C.xxzz;
  x12.xy -= i1;
  i = mod289(i); 
  float3 p = permute( permute( i.y + v3(0.0, i1.y, 1.0 ))
+ i.x + v3(0.0, i1.x, 1.0 ));
  float3 m = max(0.5 - v3(dot(x0,x0), dot(x12.xy,x12.xy), dot(x12.zw,x12.zw)), 0.0);
  m = m*m ;
  m = m*m ;
  float3 x = 2.0 * frac(p * C.www) - 1.0;
  float3 h = abs(x) - 0.5;
  float3 ox = floor(x + 0.5);
  float3 a0 = x - ox;
  m *= 1.79284291400159 - 0.85373472095314 * ( a0*a0 + h*h );
  float3 g;
  g.x = a0.x * x0.x + h.x * x0.y;
  g.yz = a0.yz * x12.xz + h.yz * x12.yw;
  return 130.0 * dot(m, g);
}
float snoise(float3 v) {
const float2  C = v2(1.0/6.0, 1.0/3.0);
const float4  D = v4(0.0, 0.5, 1.0, 2.0);
float3 i  = floor(v + dot(v, C.yyy) );
float3 x0 =   v - i + dot(i, C.xxx) ;
float3 g = step(x0.yzx, x0.xyz);
float3 l = 1.0 - g;
float3 i1 = min( g.xyz, l.zxy );
float3 i2 = max( g.xyz, l.zxy );
float3 x1 = x0 - i1 + C.xxx;
float3 x2 = x0 - i2 + C.yyy; 
float3 x3 = x0 - D.yyy;      
	i = mod289(i); 
	float4 p = permute( permute( permute( 
           i.z + v4(0.0, i1.z, i2.z, 1.0 ))
         + i.y + v4(0.0, i1.y, i2.y, 1.0 )) 
         + i.x + v4(0.0, i1.x, i2.x, 1.0 ));
float n_ = 0.142857142857; 
float3  ns = n_ * D.wyz - D.xzx;
float4 j = p - 49.0 * floor(p * ns.z * ns.z);  
float4 x_ = floor(j * ns.z);
float4 y_ = floor(j - 7.0 * x_ );    
float4 x = x_ *ns.x + ns.yyyy;
float4 y = y_ *ns.x + ns.yyyy;
float4 h = 1.0 - abs(x) - abs(y);
float4 b0 = v4( x.xy, y.xy );
float4 b1 = v4( x.zw, y.zw );
float4 s0 = floor(b0)*2.0 + 1.0;
float4 s1 = floor(b1)*2.0 + 1.0;
float4 sh = -step(h, v4(0.0));
float4 a0 = b0.xzyw + s0.xzyw*sh.xxyy ;
float4 a1 = b1.xzyw + s1.xzyw*sh.zzww ;
float3 p0 = v3(a0.xy,h.x);
float3 p1 = v3(a0.zw,h.y);
float3 p2 = v3(a1.xy,h.z);
float3 p3 = v3(a1.zw,h.w);
float4 norm = taylorInvSqrt(v4(dot(p0,p0), dot(p1,p1), dot(p2, p2), dot(p3,p3)));
p0 *= norm.x;
p1 *= norm.y;
p2 *= norm.z;
p3 *= norm.w;
float4 m = max(0.6 - v4(dot(x0,x0), dot(x1,x1), dot(x2,x2), dot(x3,x3)), 0.0);
m = m * m;
return 42.0 * dot( m*m, v4( dot(p0,x0), dot(p1,x1), dot(p2,x2), dot(p3,x3) ) );
}
float scaleShift(float x, float a, float b) { return x*a+b; }
float2 scaleShift(float2 x, float a, float b) { return x*a+b; }
float3 scaleShift(float3 x, float a, float b) { return x*a+b; }
float hash1(float x) {
    return frac(sin(x)*12345.0);
}
float hash1(float2 st) {
    return frac(sin(dot(st.xy, v2(12.9898, 78.233)))*43758.5453123);
}
float hash1(float3 v) {
    return frac(sin(dot(v.xyz ,v3(12.9898,78.233,144.7272))) * 43758.5453);
}
float2 hash2(float2 st) {
    st = v2(dot(st,v2(127.1,311.7)),
              dot(st,v2(269.5,183.3)));
    return frac(sin(st)*43758.5453123);
}
float3 hash3(float3 st) {
    st = v3(dot(st,v3(127.1,311.7,217.3)), 
              dot(st,v3(269.5,183.3,431.1)), 
              dot(st,v3(365.6,749.9,323.7)));
    return frac(sin(st)*43758.5453123);
}
float random1(float x) {
    return scaleShift(hash1(x), 2.0, -1.0);
}
float random1(float2 st) {
    return scaleShift(hash1(st), 2.0, -1.0);
}
float random1(float3 v) {
    return scaleShift(hash1(v), 2.0, -1.0);
}
float2 random2(float2 p) {
    return scaleShift(hash2(p), 2.0, -1.0);
}
float3 random3(float3 v) {
    return scaleShift(hash3(v), 2.0, -1.0);
}
float box(float2 p, float2 b, float r) {
  return length(max(abs(p)-b,0.0))-r;
}
uniform float2 resolution;
uniform float2 mouse;
uniform float time;
uniform float3 cameraPos;
uniform float3 cameraDir;
Texture2D tDiffuse;
