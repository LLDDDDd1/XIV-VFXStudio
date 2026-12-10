uniform bool cToonEnable;
uniform float cToonDark;
uniform float cToonLight;
uniform float cScale;
uniform float cAlpha;
uniform float cWidth;
#define P(r,a) (r)*v2(cos(a),sin(a)) 
#define S(v,tk) smoothstep(2.0/R.y, -2.0/R.y, abs(v)-(tk)) 
#define C(p,r) (S(length(U-p), r) + S(length(U-p*v2(1.0,-1.0)), r)) 
#define B O += (1.0-O)*

void effect() {
PSInput pin;
  pin.position = (Frag.xy * 2.0 - resolution) / min(resolution.x, resolution.y);
  pin.mouse = v2(mouse.x * 2.0 - 1.0, -mouse.y * 2.0 + 1.0);
  pin.coord = Frag.xy;
  pin.uv = Frag.xy / resolution;
  PSOutput pout;
  pout.color = v3(0.0);
  pout.opacity = 1.0;
float2 R = resolution.xy;
float2 U = pin.coord;
float2 V = U = (U+U-R) / R.y;
float3 O = v3(0.0);
U = mul(rotate2d(0.3+time), U);
float p = 0.6283; 
float x,y;
float a = gmod(gatan(U.y,U.x) + p, p+p)-p; 
U = P(length(U), a)*1.25;
x = U.x;
y = U.y = abs(U.y); 
B S( x-cScale*0.5  - cAlpha*y, 0.5*cWidth); 
pout.color = O;
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
