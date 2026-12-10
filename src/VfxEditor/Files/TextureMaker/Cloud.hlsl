uniform float cCameraTilt;
uniform float cCameraPan;
uniform float cWidth;
uniform float cHeight;
uniform float cDepth;
uniform float cIntensity;
uniform float cLightX;
uniform float cLightY;
uniform float cLightZ;
uniform float cAmbient;
uniform float cSmoothness;
uniform float cSmoothnessPower;
uniform float cThickness;
uniform float cThicknessPower;
static float3x3 m = m3( 0.00,  0.80,  0.60,
              -0.80,  0.36, -0.48,
              -0.60, -0.48,  0.64 );
float hash( float n ) {    
    return frac(sin(n)*43758.5453);
}
float noise_( in float3 x ) { 
  float3 p = floor(x);
  float3 f = frac(x);
  f = f*f*(3.0-2.0*f);
  float n = p.x + p.y*57.0 + 113.0*p.z;
  float res = lerp(lerp(lerp( hash(n+  0.0), hash(n+  1.0),f.x),
                      lerp( hash(n+ 57.0), hash(n+ 58.0),f.x),f.y),
                  lerp(lerp( hash(n+113.0), hash(n+114.0),f.x),
                      lerp( hash(n+170.0), hash(n+171.0),f.x),f.y),f.z);
  return res;
}
float fbm( float3 p ) {    
  p += time;
  float f;
  f  = 0.5000*noise_( p ); p = mul(p, m)*2.02;
  f += 0.2500*noise_( p ); p = mul(p, m)*2.03;
  f += 0.1250*noise_( p ); p = mul(p, m)*2.01;
  f += 0.0625*noise_( p );
  return f;
}
float snoise2(in float3 x) { 
  return 2.0 * noise_(x) - 1.0;
}
float sfbm( float3 p ) {    
  p += time;
  float f;
  f  = 0.5000*snoise2( p ); p = mul(p, m)*2.02;
  f += 0.2500*snoise2( p ); p = mul(p, m)*2.03;
  f += 0.1250*snoise2( p ); p = mul(p, m)*2.01;
  f += 0.0625*snoise2( p );
  return f;
}
float3x3 lookat(float3 O, float3 T, float d) {
  float3x3 M;
  float3 OT = normalize(T-O);
  M[0] = OT;
  M[2] = normalize(v3(0.0, 0.0, 1.0)-OT.z*OT)/d;
  M[1] = cross(M[2], OT);
  return M;
}
bool intersectEllipsoid(float3 R, float3 O, float3 D, out float3 P, out float3 N, out float l) {
  float3 OR = O/R, DR = D/R; 
  float OD = dot(OR,DR), OO = dot(OR,OR), DD = dot(DR,DR);
  float d = OD*OD - (OO-1.0)*DD;
  if (!((d >= 0.0) && (OD < 0.0) && (OO > 1.0))) return false;
  float t = (-OD-sqrt(d))/DD;
  P = O + t*D;
  N = normalize(P/(R*R));
  l = 2.0 * sqrt(d)/DD;
  return true;
}
void drawObj(float3 O, float3x3 M, float2 pos, int mode, inout float3 color) {
  float3 R = v3(3.0*cDepth, 3.0*cWidth, 3.0*cHeight);
  float3 D = normalize(mul(v3(1.0,pos), M)); 
  float3 L = normalize(v3(cLightX, cLightY, cLightZ));
  float3 P, N; float l;
  if (!intersectEllipsoid(R, O, D, P, N, l)) return;
  float3 Pm = P + 0.5 * l * D; 
  float3 Nm = normalize(Pm/(R*R)); 
  float3 Nn = normalize(P/R);
  float nl = clamp(dot(N,L), 0.0, 1.0) * cIntensity; 
  float nd = clamp(-dot(Nn,D), 0.0, 1.0); 
  float ns = fbm(P), ni = fbm(Pm+10.0);
  float A, l0 = 3.0;
  l = clamp(l-6.0*ni, 0.0, 1e10);
  float As = pow(cSmoothness*nd, cSmoothnessPower); 
  float Ai = 1.0 - pow(cThickness, cThicknessPower*l); 
  As = clamp(As-ns, 0.0, 1.0)*2.0; 
  if (mode == 2) {
    A = 1.0 - (1.0 - As)*(1.0 - Ai); 
  } else {
    A = (mode == 0) ? Ai : As;
  }
  A = clamp(A, 0.0, 1.0);
  nl = 0.8 * (nl + ((mode == 0) ? fbm(Pm-10.0) : fbm(P+10.0)));
#if 0 
  N = normalize(N - 0.1*(ddx(A)*M[1] + -ddy(A)*M[2])*resolution.y);
  nl = clamp(dot(N,L), 0.0, 1.0);
#endif
  float3 col = v3(lerp(nl, 1.0, cAmbient));
  color = lerp(color, col, A);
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
float2 uv = pin.position;
float z = -3.14/2.0*cCameraTilt;
float t = -PI/2.0*cCameraPan;
float3 O = v3(-15.0*cos(t)*cos(z), 15.0*sin(t)*cos(z), 15.0*sin(z)); 
float compas = t-0.2 * uv.x;
float2 dir = v2(cos(compas), sin(compas));
float3x3 M = lookat(O, v3(0.0), 5.0);
drawObj(O, M, uv, 2, pout.color);
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
