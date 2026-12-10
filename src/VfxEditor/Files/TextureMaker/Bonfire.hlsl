uniform bool cToonEnable;
uniform float cToonDark;
uniform float cToonLight;
uniform float cSpeed;
uniform float cIntensity;
uniform float cStrength;
uniform float cDensity;
uniform float cSize;
uniform float cColor;
float noiseStack(float3 pos, int octaves, float falloff) {
  float noise_ = snoise(pos);
  float off = 1.0;
  if (octaves > 1) {
    off *= falloff;
    noise_ = (1.0-off)*noise_ + off*snoise(pos);
  }
  if (octaves > 2) {
    pos *= 2.0;
    off *= falloff;
    noise_ = (1.0-off)*noise_ + off*snoise(pos);
  }
  if (octaves > 3) {
    pos *= 2.0;
    off *= falloff;
    noise_ = (1.0-off)*noise_ + off*snoise(pos);
  }
  return (1.0+noise_)/2.0;
}
float2 noiseStackUV(float3 pos, int octaves, float falloff, float diff) {
  float displaceA = noiseStack(pos, octaves, falloff);
  float displaceB = noiseStack(pos + v3(3984.293,423.21,5235.19), octaves, falloff);
  return v2(displaceA, displaceB);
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
float2 drag = v2(0.0, 0.0);
float2 offset = v2(0.0, 0.0);
float clip = 210.0;
float ypartClip = pin.coord.y/clip;
float ypartClippedFalloff = clamp(2.0-ypartClip, 0.0, 1.0);
float ypartClipped = min(ypartClip, 1.0);
float ypartClippedn = 1.0 - ypartClipped;
float xfuel = 1.0 - abs(2.0*pin.uv.x-1.0);
float realTime = cSpeed * time;
float2 coordScaled = cDensity * 0.01 * pin.coord.xy - 0.02 * v2(offset.x, 0.0);
float3 position = v3(coordScaled,0.0) + v3(1223.0,6443.0,8425.0);
float3 flow = v3(4.1*(0.5-pin.uv.x)*pow(ypartClippedn,4.0),-2.0*xfuel*pow(ypartClippedn,64.0),0.0);
float3 timing = realTime * v3(0.0,-1.7*cStrength*10.0,1.1) + flow;
float3 displacePos = v3(1.0,0.5,1.0)*2.4*position + realTime*v3(0.01,-0.7,1.3);
float3 displace3 = v3(noiseStackUV(displacePos, 2, 0.4, 0.1),0.0);
float3 noiseCoord = (v3(2.0,1.0,1.0)*position + timing + 0.4*displace3);
float noise_ = noiseStack(noiseCoord, 3, 0.4);
float flames = pow(ypartClipped, 0.3*xfuel) * pow(noise_, 0.3*xfuel);
float f = ypartClippedFalloff * pow(1.0 - flames*flames*flames, 8.0);
float fff = f*f*f;
float3 fire = cIntensity * v3(f, fff, fff*fff);
float sparkGridSize = cSize*10.0;
float2 sparkCoord = pin.coord.xy - v2(2.0*offset.x,190.0*realTime);
sparkCoord -= 30.0*noiseStackUV(0.01*v3(sparkCoord,30.0*time), 1, 0.4, 0.1);
sparkCoord += 100.0 * flow.xy;
if (gmod(sparkCoord.y/sparkGridSize,2.0) < 1.0) sparkCoord.x += 0.5 * sparkGridSize;
float2 sparkGridIndex = v2(floor(sparkCoord/sparkGridSize));
float sparkRandom = prng(sparkGridIndex);
float sparkLife = min(10.0*(1.0-min((sparkGridIndex.y + (190.0*realTime/sparkGridSize))/(24.0-20.0*sparkRandom), 1.0)), 1.0);
float3 sparks = v3(0.0);
if (sparkLife > 0.0) {
  float sparkSize = xfuel*xfuel*sparkRandom*0.08;
  float sparkRadians = 999.0*sparkRandom*2.0*PI + 2.0*time;
  float2 sparkCircular = v2(sin(sparkRadians), cos(sparkRadians));
  float2 sparkOffset = (0.5-sparkSize) * sparkGridSize * sparkCircular;
  float2 sparkModules = gmod(sparkCoord + sparkOffset, sparkGridSize) - 0.5*v2(sparkGridSize);
  float sparkLength = length(sparkModules);
  float sparksGray = max(0.0, 1.0 - sparkLength/(sparkSize*sparkGridSize));
  sparks = sparkLife * sparksGray * v3(1.0,0.3,0.0);
}
float3 color = max(fire,sparks);
float3 gray = v3(rgb2gray(color));
pout.color = lerp(gray, color, cColor);
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
