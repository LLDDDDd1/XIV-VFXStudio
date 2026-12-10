static const float cSize = 2.3;
static const float cRadius = 0.099;
uniform float cSpeed;
uniform float cColor;
uniform float cFlameEyeInnerFade;
uniform float cFlameEyeOuterFade;
uniform float cFlameEyeBorder;
float flameEyeNoise(in float2 st) {
  float2 i = floor(st);
  float2 f = frac(st);
  float a = rand(i);
  float b = rand(i + v2(1.0, 0.0));
  float c = rand(i + v2(0.0, 1.0));
  float d = rand(i + v2(1.0, 1.0));
  float2 u = f*f*(3.0-2.0*f);
  return lerp(a,b,u.x) + (c-a)*u.y*(1.0-u.x) + (d-b)*u.x*u.y;
}
float light(in float2 pos, float size, float radius, float inner_fade, float outer_fade) {
  float len = length(pos/size);
  return pow(clamp((1.0 - pow(clamp(len-radius, 0.0, 1.0), 1.0/inner_fade)), 0.0, 1.0), 1.0/outer_fade);
}
float flare(float angle, float alpha, float t) {
  float n = flameEyeNoise(v2(t+0.5+abs(angle)+pow(alpha,0.6), t-abs(angle)+pow(alpha+0.1,0.6))*7.0);
  float split = (15.0 + sin(t*2.0+n*4.0+angle*20.0+alpha*1.0*n)*(0.3+0.5+alpha*0.6*n));
  float rotate = sin(angle*20.0 + sin(angle*15.0+alpha*4.0+t*30.0+n*5.0+alpha*4.0))*(0.5 + alpha*1.5);
  float g = pow((2.0 + sin(split + n*1.5*alpha+rotate)*1.4)*n*4.0, n*(1.5-0.8*alpha));
  g *= alpha * alpha * alpha * 0.4;
  g += alpha * 0.7 + g*g*g;
  return g;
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
float f = 0.0;
float f2 = 0.0;
float t = time * cSpeed;
float alpha = light(uv, cSize, cRadius, cFlameEyeInnerFade, cFlameEyeOuterFade);
float angle = gatan(uv.x, uv.y);
float n = flameEyeNoise(v2(uv.x*20.0+time, uv.y*20.0+time));
float l = length(uv);
if (l < cFlameEyeBorder) {
  t *= 0.8;
  alpha = (1.0 - pow(((cFlameEyeBorder-l)/cFlameEyeBorder),0.22)*0.7);
  alpha = clamp(alpha-light(uv, 0.2, 0.0, 1.3, 0.7)*0.55, 0.0, 1.0);
  f = flare(angle*1.0, alpha,-t*0.5+alpha);
  f2 = flare(angle*1.0, alpha,((-t+alpha*0.5+5.38134)));
}
else if (alpha < 0.001) {
  f = alpha;
}
else {
  f = flare(angle, alpha, t)*1.3;
}
float3 col = v3(f*(1.0 + sin(angle-t*4.0)*0.3) + f2*f2*f2, 
  f*alpha + f2*f2*2.0, 
  f*alpha*0.5 + f2*(1.0 + sin(angle + t*4.0)*0.3));
float gray = rgb2gray(col);
pout.color = lerp(v3(gray), col, cColor);
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
