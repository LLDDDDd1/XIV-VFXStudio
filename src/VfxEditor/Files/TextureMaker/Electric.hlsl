uniform bool cToonEnable;
uniform float cToonDark;
uniform float cToonLight;
uniform float cFrequency;
uniform float cScale;
float4 voronoi(in float2 x) {
    float2 n = floor(x);
    float2 f = frac(x);
    float2 o;
    float2 mg, mr;
    float oldDist;
    float md = 8.0;
    for (int j=-1;j<=1; j++) {
        for (int i=-1; i<=1; i++) {
            float2 g = v2(float(i), float(j));
            o = hash2(n+g);
            float2 r = g + o - f;
            float d = dot(r,r);
            if (d<md) {
                md = d;
                mr = r;
                mg = g;
            }
        }
    }
    oldDist = md;
    md = 8.0;
    for (int j=-2;j<=2; j++) {
        for (int i=-2; i<=2; i++) {
            float2 g = v2(float(i), float(j));
            o = hash2(n+g);
            float2 r = g + o - f;
            if (dot(mr-r,mr-r)>0.0001) {
                md = min(md, dot(0.5*(mr+r), normalize(r-mr)));
            }
        }
    }
    return v4(md, mr, oldDist);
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
float pauseFreq = cFrequency;
float pauseScale = 1.0;
float scaledTime = time * 0.5;
scaledTime += 0.05 * pin.uv.x;
float sinTime = sin(pauseFreq*scaledTime);
float sinTimeOffset = sin(pauseFreq*scaledTime - 0.5*3.141);
float timeStep = scaledTime + pauseScale * (sinTime/pauseFreq);
float2 p = pin.uv;
float4 c;
p *= 4.0;
p.x = 0.5 - timeStep*3.0;
p.y = 0.5 - timeStep*3.0;
c = voronoi(p);
float cellPos = (p.y+c.z) + timeStep * 3.0;
float2 uv = pin.uv;
uv.x += 1.5*(2.0*c.x-0.33) * (uv.y-0.5);
uv.x *= cScale;
p = uv;
p.y = max(p.y, 0.5);
p *= 12.0; 
p.x += timeStep*16.0;
p.y += timeStep*32.0;
c = voronoi(p);
float d= 0.0;
float edgeScale = 1.0-2.0*abs(pin.uv.x-0.5);
float scaleMulti = pow(0.5*sinTime + 0.5, 2.0);
float dScale = 2.0*edgeScale*(0.25+0.75*pow(0.5*sinTimeOffset+0.5,2.0));
p.y = 0.5*12.0 - timeStep*6.0;
c = dScale * voronoi(p);
d = (uv.y + c.x-0.75);
p.x = uv.x*12.0 - timeStep*6.0;
p.y = 4.5*12.0 - timeStep*3.0;
c = dScale*voronoi(p);
d = lerp(d, (uv.y-c.x-0.25), 0.5);
d = 1.0-abs(d);
float lineWidth = d+0.025*scaleMulti*edgeScale;
float4 outcolor = lerp(v4(0,1,1.5,1), v4(1,2,2.0,1), scaleMulti)*smoothstep(1.0, 1.005, lineWidth);
outcolor += edgeScale*pow(scaleMulti*smoothstep(0.75, 1.005, lineWidth), 16.0) * 0.5*v4(.8,1,2.0,1);
outcolor += 0.5*v4(.1, 0.05, 0.2, 1);
pout.color = outcolor.xyz;
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
