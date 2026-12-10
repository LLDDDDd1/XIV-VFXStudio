uniform float cRadius;
uniform float cInnerRadius;
uniform float cInnerRadius2;
float circle(float2 p, float r, float width) {
  float d = 0.0;
  d += smoothstep(1.0, 0.0, width*abs(p.x-r));
  return d;
}
float arc(float2 p, float r, float a, float width) {
  float d = 0.0;
  if (abs(p.y) < a) {
    d += smoothstep(1.0, 0.0, width*abs(p.x-r));
  }
  return d;
}
float rose(float2 p, float t, float width) {
  const float a0 = 6.0;
  float d = 0.0;
  p.x *= 7.0 + 8.0 * t;
  d += smoothstep(1.0, 0.0, width*abs(p.x-sin(a0*p.y)));
  d += smoothstep(1.0, 0.0, width*abs(p.x-abs(sin(a0*p.y))));
  d += smoothstep(1.0, 0.0, width*abs(abs(p.x)-sin(a0*p.y)));
  d += smoothstep(1.0, 0.0, width*abs(abs(p.x)-abs(sin(a0*p.y))));
  return d;
}
float rose2(float2 p, float t, float width) {
  const float a0 = 6.0;
  float d = 0.0;
  p.x *= 7.0 + 8.0 * t;
  d += smoothstep(1.0, 0.0, width*abs(p.x-cos(a0*p.y)));
  d += smoothstep(1.0, 0.0, width*abs(p.x-abs(cos(a0*p.y))));
  d += smoothstep(1.0, 0.0, width*abs(abs(p.x)-cos(a0*p.y)));
  d += smoothstep(1.0, 0.0, width*abs(abs(p.x)-abs(cos(a0*p.y))));
  return d;
}
float spiral(float2 p, float width) {
  float d = 0.0;
  d += smoothstep(1.0, 0.0, width*abs(p.x-0.5*p.y/PI));
  d += smoothstep(1.0, 0.0, width*abs(p.x-0.5*abs(p.y)/PI));
  d += smoothstep(1.0, 0.0, width*abs(abs(p.x)-0.5*p.y/PI));
  d += smoothstep(1.0, 0.0, width*abs(abs(p.x)-0.5*abs(p.y)/PI));
  return d;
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
float2 p = pin.position * 0.7;
float2 f = v2(length(p), gatan(p.y, p.x));
float T0 = cos(0.3*time);
float T1 = 0.5 + 0.5*T0;
float T2 = sin(0.15*time);
float m0 = 0.0;
float m1 = 0.0;
float m2 = 0.0;
float m3 = 0.0;
float m4 = 0.0;
if (f.x < cRadius) {
  f.y += 0.1 * time;
  float2 c;
  float2 f2;
  c = v2(0.225 -0.1*T0, PI/4.0);
  if (f.x < 0.25) {
    for (float i=0.0; i<2.0; ++i) {
      f2 = gmod(f,c)-0.5*c;
      m0 += spiral(v2(f2.x, f2.y), 192.0);
    }
  }
  c = v2(0.225 -0.1*T0, PI/4.0);
  if (f.x < cInnerRadius) {
    for (float i=0.0; i<2.0; ++i) {
      f.y += PI/8.0;
      f2 = gmod(f,c)-0.5*c;
      m1 += rose((0.75-0.5*T0)*f2, 0.4*T1, 24.0);
      m1 += rose2((0.5+0.5*T1)*f2, 0.2+0.2*T0, 36.0);
    }
  }
  c = v2(0.6 -0.2*T0, PI/4.0);
  if (f.x > cInnerRadius2) {
    for (float i=0.0; i<2.0; ++i) {
      f.y += PI/8.0;
      f2 = gmod(f,c)-0.5*c;
      m2 += spiral(v2((0.25+0.5*T1)*f2.x, f2.y), 392.0);
    }
  }
  m4 += circle(f, 0.040, 192.0);
  m4 += circle(f, cInnerRadius2, 192.0);
  m4 += circle(f, cInnerRadius, 192.0);
}
float z = m0+m1+m2+m3+m4;
z *= z;
z = clamp(z, 0.0, 1.0);
pout.color = v3(z);
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
