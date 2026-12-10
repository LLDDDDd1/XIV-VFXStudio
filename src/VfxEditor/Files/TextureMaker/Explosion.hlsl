uniform float cCameraTilt;
uniform float cCameraPan;
uniform float cExplosionRadius;
uniform float cExplosionDownScale;
uniform float cExplosionGrain;
uniform float cExplosionSpeed;
uniform float cExplosionBallness;
uniform float cExplosionGrowth;
uniform float cExplosionFade;
uniform float cExplosionDensity;
uniform float cExplosionContrast;
uniform float cExplosionRollingInitDamp;
uniform float cExplosionRollingSpeed;
uniform float cExplosionDelayRange;
uniform float cExplosionBallSpread;
#define CAM_ROTATION_SPEED 11.7
#define CAM_TILT .15				
#define CAM_DIST 3.8
#define MAX_MULT_EXPLOSIONS 5
static float explosion_seed = 0.0;			
static const int steps = 64;				
static float thinout_smooth = 0.7;			
static float2 brightness = v2(3.0, 2.2);	
static float2 brightrad = v2(1.3, 1.0);	
static float4 colBottom = v4(1.2,0.94,0.42,0.7);
static float4 colTop = v4(0.15,0.15,0.15,0.1);
static float color_low = 0.25;				
static const int mult_explosions = MAX_MULT_EXPLOSIONS;	
static float variation_seed = 0.0;			
static float delay_seed = 0.0;				
	#define FOG
	#define STARS
    	#define STARDISTANCE 250.2
    	#define STARBRIGHTNESS 0.3
    	#define STARDENCITY 0.05
	#define DAY_NIGHT_CYCLE_TIME 20.
	#define NIGHT_COLORING v3(.92,.95,1.)
	#define CORRIDOR_LIGHT v3(1.,1.,.9)
	#define ENLIGHTEN_PASSAGE .75
	#define FLOOR_LIGHT_STRENGTH 1.
struct Ball
{
  float3 offset;
  float3 dir;
  float delay;
};
Ball make_Ball(float3 offset, float3 dir, float delay) { Ball r; r.offset = offset; r.dir = dir; r.delay = delay; return r; }
static Ball balls[MAX_MULT_EXPLOSIONS];
float getTime() {
  float tmax = 1.0 + cExplosionDelayRange;
#if defined (ALTERNATE_MOUSE) && !defined (SHADERTOY_APP)
  if( iMouse.z > 0.0 ) return mouse.y/resolution.y*tmax;
#endif
  return frac(time * cExplosionSpeed / tmax) * tmax;
}
float hash( float n ) {
  return frac(cos(n)*41415.92653);	
}
float2 hash2( float n ) {
    return frac(sin(v2(n,n+1.0))*v2(13.5453123,31.1459123));
}
float3 hash3( float n ) {
    return frac(sin(v3(n,n+1.0,n+2.0))*v3(13.5453123,31.1459123,37.3490423));
}
float hash13(float3 p3) {
  p3 = frac(p3 * v3(.1031,.11369,.13787));
  p3 += dot(p3, p3.yzx + 19.19);
  return frac((p3.x + p3.y) * p3.z);
}
#ifdef NOISE_LUT
float noise_( in float3 x ) {
  float3 f = frac(x);
  float3 p = x - f; 
#ifndef LOW_Q		
  f = f*f*(3.0-2.0*f);
#endif
  float2 uv = (p.xy+v2(37.0,17.0)*p.z) + f.xy;
  float2 rg = SAMPLE(iChannel0, (uv+ 0.5)/256.0, -100.0 ).yx;
  return lerp( rg.x, rg.y, f.z );
}
#else
float noise_( in float3 x ) {
  float3 f = frac(x);
  float3 p = x - f; 
#ifndef LOW_Q		
  f = f*f*(3.0-2.0*f);
#endif
  float n = p.x + p.y*157.0 + 113.0*p.z;
  return lerp(lerp(lerp( hash(n+  0.0), hash(n+  1.0),f.x),
                 lerp( hash(n+157.0), hash(n+158.0),f.x),f.y),
             lerp(lerp( hash(n+113.0), hash(n+114.0),f.x),
                 lerp( hash(n+270.0), hash(n+271.0),f.x),f.y),f.z);
}
#endif
float fbm( float3 p, float3 dir ) {
  float f;
#ifndef LOW_Q
  float3 q = p - dir; f  = 0.50000*noise_( q );
  q = q*2.02 - dir; f += 0.25000*noise_( q );
  q = q*2.03 - dir; f += 0.12500*noise_( q );
  q = q*2.01 - dir; f += 0.06250*noise_( q );
  q = q*2.02 - dir; f += 0.03125*noise_( q );
#elif LOW_Q == 1
  float3 q = p - dir; f  = 0.50000*noise_( q );
  q = q*2.02 - dir; f += 0.25000*noise_( q );
  q = q*2.03 - dir; f += 0.12500*noise_( q );
  q = q*2.04 - dir; f += 0.08250*noise_( q );
#elif LOW_Q == 2
  float3 q = p - dir; f  = 0.50000*noise_( q );
  q = q*2.14 - dir; f += 0.29000*noise_( q );
  q = q*2.25 - dir; f += 0.16500*noise_( q );
#endif
  return f;
}
float tri(in float x) {
  return abs(frac(x)-.5);
}
float3 tri3(in float3 p) {
  return v3( tri(p.z+tri(p.y*1.)), tri(p.z+tri(p.x*1.)), tri(p.y+tri(p.x*1.)));
}
float triNoise3d(in float3 p, in float spd, float ti) {
  float z=1.1;
  float rz = 0.;
  float3 bp = p*1.5;
  for (float i=0.; i<=3.; i++ ) {
    float3 dg = tri3(bp);
    p += (dg+spd);
    bp *= 1.9;
    z *= 1.5;
    p *= 1.3;
    rz+= (tri(p.z+tri(p.x+tri(p.y))))/z;
    bp += 0.14;
  }
  return rz;
}
float fogmap(in float3 p, in float d, float ti) {
  p.x *= .4;
  p.x += ti*1.5;
  p.z += sin(p.x*.5);
  p.z *= .4;
  return max(triNoise3d(p*.3/(d+20.),0.2, ti)-.4, 0.)*(smoothstep(0.,25.,p.y));
}
float3 clouds(in float3 col, in float3 ro, in float3 rd, in float mt, float ti, in float3 cloudcolor) {
  float d = 1.5;	
  for(int i=0; i<7; i++) {
    if (d>mt) break;
    float3  pos = ro + rd*d;
    float rz = fogmap(pos, d, ti);
    col = lerp(col,cloudcolor,clamp(rz*smoothstep(d-0.4,2.+d*1.75,mt),0.,1.) );
    d *= 1.5+0.3;
  }
  return col;
}
float stars(float3 ray) {
  float3 p = ray * STARDISTANCE;
  float brigtness = smoothstep(1.0 - STARDENCITY, 1.0, hash13(floor(p)));
  return smoothstep(STARBRIGHTNESS, 0., length(frac(p) - 0.5)) * brigtness;
}
float4 computeColour( float density, float radius, float bright ) {
  float4 result = v4( v3(lerp( 1.0, color_low, density )), density );
  result *= lerp( colBottom, colTop, min( (radius+0.5)*0.588, 1.0 ) ) * bright;
  return result;
}
float densityFn( in float3 p, in float r, float t, in float3 dir, float seed ) {
  float den = cExplosionBallness + (cExplosionGrowth+cExplosionBallness)*log(t)*r;
  den -= (2.5+cExplosionBallness)*pow(t,cExplosionFade)/r;
  if ( den <= -3. ) return -1.;
#ifdef SHOW_BOUNDS
  p = 0.5 * normalize(p);
  return abs(p.y);
#endif
  float s = seed-(cExplosionRollingSpeed/(sin(min(t*3.,1.57))+cExplosionRollingInitDamp));
  dir *= s;
  p = -cExplosionGrain*p/(dot(p,p)*cExplosionDownScale);
  float f = fbm( p, dir );
  den += 4.0*f;
  return den;
}
void calcDens( in float3 pos, out float rad, out float r, out float rawDens, in float t, in float foffset, out float4 col, in float bright ) {
  float radiusFromExpCenter = length(pos);
  rad = radiusFromExpCenter / cExplosionRadius;
  r = 0.0;
  rawDens = 0.0;
  col = v4(0.0);
  for ( int k = 0; k < mult_explosions; ++k )
  {
    float t0 = t - balls[k].delay;
    if ( t0 < 0.0 || t0 > 1.0 ) continue;
    float3 p = pos - balls[k].offset * foffset;
    float radiusFromExpCenter0 = length(p);
    float r0 = cExplosionDownScale * radiusFromExpCenter0 / cExplosionRadius;
    if( r0 > 1.0 ) continue;
    float rawDens0 = densityFn( p, r0, t0, balls[k].dir, explosion_seed + 33.7*float(k) ) * cExplosionDensity;
#ifndef SHOW_BOUNDS
    rawDens0 *= 1.-smoothstep(thinout_smooth,1.,r0);
#endif
#ifndef OLD_COLORING
    float dens = clamp( rawDens0, 0.0, 1.0 );
    float4 col0 = computeColour(dens, r0*(brightrad.x+brightrad.y*rawDens0), bright);	
#ifndef SHOW_BOUNDS
    col0.a *= (col0.a + .4) * (1. - r0*r0);
    col0.rgb *= col0.a;
#else
    col0.a *= 5.;
#endif
    col += col0;
    rawDens = max(rawDens, rawDens0);
#else
    if ( rawDens0 > rawDens ) {
      rawDens = rawDens0;
      r = r0;
    }
#endif
  }
#ifdef SHOW_BOUNDS
  col /= float(mult_explosions);
#endif
}
#ifdef OLD_COLORING
void contributeDens( in float rad, in float r, in float rawDens, in float bright, out float4 col, inout float4 sum ) {
  float dens = min( rawDens, 1.0 );	
  col = computeColour(dens, r*(brightrad.x+brightrad.y*rawDens), bright);	
#ifndef SHOW_BOUNDS
  col.a *= (col.a + .4) * (1. - r*r);
  col.rgb *= col.a;
  sum = sum + col*(1.0 - sum.a);
  sum.a+=0.15*col.a;
#else
  col.a *= 5.;
	  sum = max(sum, col);
#endif
}
#endif
#ifndef OLD_COLORING
void contributeColor( in float4 col, inout float4 sum ) {
#ifndef SHOW_BOUNDS
  sum = sum + col*(1.0 - sum.a);
  sum.a+=0.15*col.a;
#else
	  sum = max(sum, col);
#endif
}
#endif
float4 raymarch( in float3 rayo, in float3 rayd, in float2 expInter, in float t, out float d ) {
  float4 sum = v4( 0.0 );
  float step = 1.5 / float(steps);
  float3 pos = rayo + rayd * (expInter.x);	
  float march_pos = expInter.x;
  d = 4000.0;
  float tmax = 1.0 + cExplosionDelayRange;
  float t_norm = t / tmax;
  float smooth_t = sin(t_norm*2.1);	
  float t1 = 1.0 - t_norm;	
  float bright = brightness.x + brightness.y * t1*t1;
  for( int i=0; i<steps; i++ ) {
    if ( sum.a >= 0.98 ) { d = march_pos; break; }
    if ( march_pos >= expInter.y ) break;
    float rad, r, rawDens;
    float4 col;
    calcDens( pos, rad, r, rawDens, t, smooth_t, col, bright );
    if ( rawDens <= 0.0 ) {
      float s = step * 2.0;
      pos += rayd * s;
      march_pos += s;
      continue;
    }
#ifdef OLD_COLORING
    contributeDens( rad, r, rawDens, bright, col, sum );
#else
    contributeColor( col, sum );
#endif
    float stepMult = 1.0 + (1.-clamp(rawDens+col.a,0.,1.));
    pos += rayd * step * stepMult;
    march_pos += step * stepMult;
  }
#ifdef SHOW_BOUNDS
  if ( sum.a < 0.1 ) {
    sum = v4(0.,0.,.5,0.1);
  }
#endif
  return clamp( sum, 0.0, 1.0 );
}
float2 iSphere(in float3 ro, in float3 rd, in float rad) {
  float b = dot(ro, rd);					
  float c = dot(ro, ro) - rad * rad;		
  float h = b*b - c; 
  if(h < 0.0) { 
    return v2(-1.0);
  }
  h *= 0.5;		
  return v2(-b-h, -b+h);
}
float3 computePixelRay( in float2 p, out float3 cameraPos ) {
  float camRadius = CAM_DIST;
  float a = time*CAM_ROTATION_SPEED;
  float b = CAM_TILT * sin(a * .014);
  a = cCameraPan;
  b = cCameraTilt - 0.5;
  float phi = b * 3.14;
  float camRadiusProjectedDown = camRadius * cos(phi);
  float theta = a * PI2;
  float xoff = camRadiusProjectedDown * cos(theta);
  float zoff = camRadiusProjectedDown * sin(theta);
  float yoff = camRadius * sin(phi);
  cameraPos = v3(xoff,yoff,zoff);
  float3 target = v3(0.);
  float3 fo = normalize(target-cameraPos);
  float3 ri = normalize(v3(fo.z, 0., -fo.x ));
  float3 up = normalize(cross(fo,ri));
  float fov = .5;
  float3 rayDir = normalize(fo + fov*p.x*ri + fov*p.y*up);
  return rayDir;
}
void setup() {
  balls[0] = make_Ball(
    v3(0.),
    v3(0.,.7,0.),		
    0.0
  );
  float pseed = variation_seed;
  float tseed = delay_seed;
  float maxdelay = 0.0;
  for ( int k = 1; k < mult_explosions; ++k ) {
    float pseed = variation_seed + 3. * float(k-1);
    float tseed = delay_seed + 3. * float(k-1);
    float2 phi = hash2(pseed) * v2(2.*PI, PI*cExplosionBallSpread);
    float2 tilted = v2( sin(phi.y), cos(phi.y) );
    float3 rotated = v3( tilted.x * cos(phi.x), tilted.y, tilted.x * sin(phi.x) );
    balls[k].offset = 0.7 * rotated; 
    balls[k].dir = normalize( balls[k].offset );
    balls[k].delay = cExplosionDelayRange * hash(tseed);
    pseed += 3.;
    tseed += 3.;
    maxdelay = max(maxdelay, balls[k].delay);
  }
  if ( maxdelay > 0.0 ) {
	    for ( int k = 0; k < mult_explosions; ++k ) {
      balls[k].delay *= cExplosionDelayRange / maxdelay;
    }
  }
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
#ifdef LOW_Q
  grain *= 1.0 + 0.1 * float(LOW_Q);
  growth *= 1.0 - 0.1 * float(LOW_Q);
  ballness *= 0.85;
#endif
  float t = getTime();
  setup();
  float3 rayDir, cameraPos;
  rayDir = computePixelRay( pin.position, cameraPos );
  float4 col = v4(0.);
  float d = 4000.0;
  float2 boundingSphereInter = iSphere( cameraPos, rayDir, cExplosionRadius );
  if ( boundingSphereInter.x > 0. ) {
    col = raymarch( cameraPos, rayDir, boundingSphereInter, t, d );
  }
  col.xyz = col.xyz*col.xyz*(1.0+cExplosionContrast*(1.0-col.xyz));
  pout.color = v3(rgb2gray(lerp( v3(0.0), col.xyz, col.a )));
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
