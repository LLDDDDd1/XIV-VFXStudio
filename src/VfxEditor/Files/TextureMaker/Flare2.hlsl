uniform float cIntensity;
uniform float cPowerExponent;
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
const float part_int_div = 40000.;                            
const float part_int_factor_min = 0.1;                        
const float part_int_factor_max = 100.2;                        
const float mp_int = 12.0;
const float ppow = 2.3;
const float2 part_starhv_dfac = v2(9., 0.32);                 
const float part_starhv_ifac = 0.25;                          
const float2 part_stardiag_dfac = v2(13., 0.61);              
const float part_stardiag_ifac = 0.19;                        
const float dist_factor = 3.0;
float2 p = v2(0.5);
float dist = distance(pin.uv, p);
float2 uvp = pin.uv - p;
float2 A = sin(v2(0.0, 1.57) + time);
uvp = mul(m2(A, -A.y, A.x), uvp);
float distv = distance(uvp * part_starhv_dfac + p, p);
float disth = distance(uvp * part_starhv_dfac.yx + p, p);
float2 uvd = 0.7071 * v2(dot(uvp, v2(1.0, 1.0)), dot(uvp, v2(1.0, -1.0)));
float distd1 = distance(uvd * part_stardiag_dfac + p, p);
float distd2 = distance(uvd * part_stardiag_dfac.yx + p, p);
float pint1 = 1.0 / (dist * dist_factor + 0.015);
pint1 += part_starhv_ifac / (disth * dist_factor + 0.01);
pint1 += part_starhv_ifac / (distv * dist_factor + 0.01);
pint1 += part_stardiag_ifac / (distd1 * dist_factor + 0.01);
pint1 += part_stardiag_ifac / (distd2 * dist_factor + 0.01);
  float pint = part_int_factor_max * (pow(pint1, ppow) / part_int_div) * mp_int * cIntensity;
  pint = pow(pint, cPowerExponent);
  pout.color = v3(pint);
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
