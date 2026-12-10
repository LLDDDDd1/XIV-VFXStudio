uniform float cRadius;
uniform float cColor;
struct Ray {
  float3 o;
  float3 dir;
};
Ray make_Ray(float3 o, float3 dir) { Ray r; r.o = o; r.dir = dir; return r; }
struct Intersect {
  float3 pos;
  float3 norm;
};
static float4 obj;  
static const float eps = 1e-3;
static const int iterations = 15;
static const float exposure = 0.3;
static const float gamma = 2.2;
static const float intensity = 50.0;
static const float cCamPanRadius = 10000.0;
static const float2 txCamPos = v2(0.0, 0.0);
static const float2 txCamForward = v2(1.0, 0.0);
bool intSphere(in float4 sp, in float3 ro, in float3 rd, in float tm, out float t) {
  bool r = false;
  float3 d = ro - sp.xyz;
  float b = dot(rd, d);
  float c = dot(d,d) - sp.w*sp.w;
  t = b*b-c;
  if (t > 0.0) {
    t = -b-sqrt(t);
    r = (t > 0.0) && (t < tm);
  }
  return r;
}
float hash(float n) { return frac(sin(n) * 783.5453123); }
float noise_(in float3 x) {
  float3 p = floor(x);
  float3 f = frac(x);
  f = f*f*(3.0-2.0*f);
  float n = p.x + p.y * 157.0 + 113.0 * p.z;
  return lerp(lerp(lerp(hash(n+  0.0), hash(n+  1.0), f.x),
                 lerp(hash(n+157.0), hash(n+158.0), f.x), f.y),
             lerp(lerp(hash(n+113.0), hash(n+114.0), f.x),
                 lerp(hash(n+270.0), hash(n+271.0), f.x), f.y), f.z);
}
float fbm(float3 p) {
  const float3x3 m = m3(1.0);
  float3 q = 0.1 * p;
  float f;
  f = 0.5000 * noise_(q); q = mul(q, m)*2.01;
  f += 0.2500 * noise_(q); q = mul(q, m)*2.02;
  f += 0.1250 * noise_(q); q = mul(q, m)*2.03;
  f += 0.0625 * noise_(q);
  return f;
}
float sdSphere(float4 sp, float3 p) {
  return length(p - sp.xyz) - sp.w;
}
float dfSunSurface(float3 p) {
  float cs = cos(time * 0.1);
  float si = sin(time * 0.1);
  float2x2 rM = m2(cs, si, -si, cs);
  p.xz = mul(rM, p.xz);
  return max(0.0, sdSphere(obj + v4(0.0, 0.0, 0.0, -1.0), p) + fbm(p*60.0+time*2.0) * 0.15);
}
float3 firePalette(float i) {
  float T = 900.0 + 3500.0 * i; 
  float3 L = v3(7.4, 5.6, 4.4); 
  L = pow(L, v3(5.0)) * (exp(1.43876719683e5/(T*L))-1.0);
  return 1.0 - exp(-5e8/L); 
}
float3 rayMarch(float3 ro, float3 rd, float2 uv, out float dist) {
  float ld = 0.0, td = 0.0, w;
  float d = 1.0, t = 0.0;
  const float h = 0.25;
  float tc = 0.0;
  float2 seed = uv + frac(time);
  for (int i=0; i<30; i++) {
    if (td > (1.0 - 0.02) || d < 0.001*t || t>12.0)  break;
    d = dfSunSurface(ro + t*rd);
    ld = (h-d) * step(d, h);
    w = (1.0 - td) * ld;
    tc += w*w + 1.0/70.0;  
    td += w;
    #ifdef DITHERING
    d = abs(d) * (0.9 + 0.4*rnd(seed*v2(i)));
    #endif
    t += d * 0.5;
  }
  dist = clamp(d, 0.0, 1.0);
  return firePalette(tc);
}
void initScene() {
  obj = v4(0.0, 0.0, 0.0, 5.0 - 3.5 * (1.0 - cRadius));
}
Ray calcFragmentRay(float2 uv) {
  float3 camPos = v3(0.0, 0.0, 12.0);
  float3 camForward = v3(0.0, 0.0, -1.0);
  float3 camRight = normalize(cross(v3(0.0, 1.0, 0.0), camForward));
  float3 camUp = cross(camForward, camRight);
  return make_Ray(camPos, normalize(uv.x * camRight + uv.y * camUp + camForward));
}
bool intObjs(float3 ro, float3 rd, out Intersect hit) {
  bool r = false;
  float t = 0.0, tm = cCamPanRadius;
  if (intSphere(obj, ro, rd, tm, t)) {
    tm = t; r = true;
    hit.pos = ro + tm * rd;
    hit.norm = normalize(hit.pos - obj.xyz);
  }
  return r;
}
bool inShadow(float3 ro, float3 rd) {
  float t, tm = cCamPanRadius;
  if (intSphere(obj, ro, rd, tm, t)) return true;
  return false;
}
float3 calcShading(Ray ray, Intersect hit, float2 uv, out float sunDist) {
  float3 col = rayMarch(hit.pos, ray.dir, uv, sunDist);
  return col;
}
float3 rayTrace(float2 fragCoord) {
  float2 uv = fragCoord / resolution - v2(0.5);
  Ray ray = calcFragmentRay(uv);
  float mask = 1.0; 
  float3 color = v3(0.0); 
  for (int i=0; i <= iterations; i++) {
    Intersect hit;
    if (intObjs(ray.o, ray.dir, hit)) {
      float sunDist = 0.0;
      color += mask * calcShading(ray, hit, uv, sunDist);
      mask *= sunDist;
      ray.o = hit.pos + eps * ray.dir;
    } else {
      color += mask * v3(0.0);
      break;
    }
  }
  return color;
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
initScene();
float3 col0 = rayTrace(pin.coord + v2(0.0, 0.0));
float3 col1 = rayTrace(pin.coord + v2(0.5, 0.0));
float3 col2 = rayTrace(pin.coord + v2(0.0, 0.5));
float3 col3 = rayTrace(pin.coord + v2(0.5, 0.5));
float3 col = 0.25 * (col0 + col1 + col2 + col3);
float3 gray = v3(rgb2gray(col));
pout.color = lerp(gray, col, cColor);
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
