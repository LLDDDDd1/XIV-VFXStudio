uniform bool cToonEnable;
uniform float cToonDark;
uniform float cToonLight;
uniform float cSize;
uniform float cLifeTime;
uniform float cGravity;
uniform float cCount;
#define SEED 0.12345679
#define GRAV v2(0,-.26)
#define SIZE 0.024
#define DIE_TIME 0.9
#define PARTICLE_COUNT 500.0
float particle(float2 uv, float identifier, float2 anchor, float2 velocity, float creationTime) {
    float particleTime = max(0., time - creationTime);
    float size = max(0., cLifeTime - particleTime) * cSize;
    float2 velocityOffset = velocity * particleTime;
    float2 gravityOffset = v2(0,-cGravity) * pow(particleTime, 1.798);
    float2 point_ = anchor + velocityOffset + gravityOffset;
    float dist = distance(uv, point_);
    float hit = smoothstep(size, 0., dist);
    return hit;
}
float3 currentColor() {
    float c = time * 0.2;
    float r = sin(c*PI)/2. + .5;
    float g = sin((c+.6)*PI)/2. +.5;
    float b = sin((c+1.2)*PI)/2. + .5;
    return v3(r,g,b);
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
float3 col = v3(0.);
for (float i=0.0; i<PARTICLE_COUNT; i++) {
    if (i>=cCount) break;
    float seed = SEED + floor(i/cCount+time);
    float2 anchor = v2(0.5, 0.5);
    float2 velocity = v2(lerp(-.5, .5, rand(v2(seed,i))),lerp(-.5, .5, rand(v2(i,seed)/3.)));
    float creationTime = time - frac(i/cCount + time);
    col += particle(pin.uv, 0., anchor, velocity, creationTime) * currentColor();
}
col = smoothstep(.6, .9, col);
pout.color = v3(rgb2gray(col));
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
