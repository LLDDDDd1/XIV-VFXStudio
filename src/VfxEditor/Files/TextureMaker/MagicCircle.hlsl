float2 rotate(float2 p, float rad) {
  float2x2 m = m2(cos(rad), sin(rad), -sin(rad), cos(rad));
  return mul(p, m);
}
float2 translate(float2 p, float2 diff) {
  return p - diff;
}
float2 scale(float2 p, float r) {
  return p * r;
}
float circle(float pre, float2 p, float r1, float r2, float power) {
  float l = length(p);
  if (r1 < l && l < r2) pre = 0.0;
  float d = min(abs(l-r1), abs(l-r2));
  float res = power / d;
  return clamp(pre + res, 0.0, 1.0);
}
float rectangle(float pre, float2 p, float2 half1, float2 half2, float power) {
  p = abs(p);
  if ((half1.x < p.x || half1.y < p.y) && (p.x < half2.x && p.y < half2.y)) {
    pre = max(0.01, pre);
  }
  float dx1 = (p.y < half1.y) ? abs(half1.x - p.x) : length(p - half1);
  float dx2 = (p.y < half2.y) ? abs(half1.x - p.x) : length(p - half2);
  float dy1 = (p.x < half1.x) ? abs(half1.y - p.y) : length(p - half1);
  float dy2 = (p.x < half2.x) ? abs(half1.y - p.y) : length(p - half2);
  float d = min(min(dx1, dx2), min(dy1, dy2));
  float res = power / d;
  return clamp(pre + res, 0.0, 1.0);
}
float radiation(float pre, float2 p, float r1, float r2, int num, float power) {
  float angle = 2.0 * PI / float(num);
  float d = 1e10;
  for (int i=0; i<360; i++) {
    if (i >= num) break;
    float _d = (r1 < p.y && p.y < r2) ? abs(p.x) : min(length(p-v2(0.0, r1)), length(p-v2(0.0, r2)));
    d = min(d, _d);
    p = rotate(p, angle);
  }
  float res = power / d;
  return clamp(pre + res, 0.0, 1.0);
}
float3 scene(float2 p) {
  float dest = 0.0;
  p = scale(p, sin(PI*time/1.0) * 0.02+1.1);
 {
  float2 q = p;
  q = rotate(q, time * PI / 6.0);
  dest = circle(dest, q, 0.85, 0.9, 0.006);
  dest = radiation(dest, q, 0.87, 0.88, 36, 0.0008);
 }
 {
  float2 q = p;
  q = rotate(q, time * PI / 6.0);
  const int n = 6;
  float angle = PI / float(n);
  q = rotate(q, floor(gatan(q.x, q.y) / angle + 0.5) * angle);
  for (int i=0; i<n; i++) {
    dest = rectangle(dest, q, v2(0.85/sqrt(2.0)), v2(0.85/sqrt(2.0)), 0.0015);
    q = rotate(q, angle);
  }
 }
 {
   float2 q = p;
   dest = circle(dest, q, 0.5, 0.55, 0.002);
 }
 {
  float2 q = p;
  q = rotate(q, -time * PI / 6.0);
  const int n = 3;
  float angle = PI / float(n);
  q = rotate(q, floor(gatan(q.x, q.y) / angle + 0.5) * angle);
  for (int i=0; i<n; i++) {
    dest = rectangle(dest, q, v2(0.36, 0.36), v2(0.36, 0.36), 0.0015);
    q = rotate(q, angle);
  }
 }
 {
  float2 q = p;
  q = rotate(q, -time * PI / 6.0);
  const int n = 12;
  q = rotate(q, 2.0 * PI / float(n) / 2.0);
  float angle = 2.0 * PI / float(n);
  for (int i=0; i<n; i++) {
    dest = circle(dest, q-v2(0.0, 0.53), 0.001, 0.035, 0.004);
    dest = circle(dest, q-v2(0.0, 0.53), 0.001, 0.001, 0.001);
    q = rotate(q, angle);
  }
 }
 {
  float2 q = p;
  q = rotate(q, time * PI / 6.0);
  dest = radiation(dest, q, 0.25, 0.3, 12, 0.005);
 }
 {
  float2 q = p;
  q = rotate(q, -time * PI / 6.0);
  const int n = 3;
  float angle = PI / float(n);
  q = rotate(q, floor(gatan(q.x, q.y) / angle + 0.5) * angle);
  for (int i=0; i<n; i++) {
    dest = rectangle(dest, q, v2(0.15, 0.15), v2(0.15, 0.15), 0.0015);
    q = rotate(q, angle);
  }
 }
 {
  float2 q = p;
  q = rotate(q, time * PI / 6.0);
  dest = radiation(dest, q, 0.1, 0.1, 12, 0.005);
 }
  return v3(pow(dest, 2.5));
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
pout.color = scene(pin.position);
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
