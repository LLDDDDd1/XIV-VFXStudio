uniform float cIntensity;
uniform float cStrength;
uniform float cPower;
uniform float cRange;
uniform float cWidth;
uniform float cColor;
float2 hash( float2 p ) {
	p = v2( dot(p,v2(127.1,311.7)),
			 dot(p,v2(269.5,183.3)) );
	return -1.0 + 2.0*frac(sin(p)*43758.5453123);
}
float noise_( in float2 p ) {
	const float K1 = 0.366025404; 
	const float K2 = 0.211324865; 
	float2 i = floor( p + (p.x+p.y)*K1 );
	float2 a = p - i + (i.x+i.y)*K2;
	float2 o = (a.x>a.y) ? v2(1.0,0.0) : v2(0.0,1.0);
	float2 b = a - o + K2;
	float2 c = a - 1.0 + 2.0*K2;
	float3 h = max( 0.5-v3(dot(a,a), dot(b,b), dot(c,c) ), 0.0 );
	float3 n = h*h*h*h*v3( dot(a,hash(i+0.0)), dot(b,hash(i+o)), dot(c,hash(i+1.0)));
	return dot( n, v3(70.0) );
}
float fbm(float2 uv) {
	float f;
	float2x2 m = m2( 1.6,  1.2, -1.2,  1.6 );
	f  = 0.5000*noise_( uv ); uv = mul(uv, m);
	f += 0.2500*noise_( uv ); uv = mul(uv, m);
	f += 0.1250*noise_( uv ); uv = mul(uv, m);
	f += 0.0625*noise_( uv ); uv = mul(uv, m);
	f = 0.5 + 0.5*f;
	return f;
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
float2 q = pin.uv;
q.y *= 2.0 - 1.0 * cPower;
float T3 = max(3.0, 1.25 * cStrength) * time;
q.x = gmod(q.x, 1.0) - 0.5;
q.y -= 0.25;
float n = fbm(cStrength * q - v2(0, T3));
float c = 2.0 * cIntensity - 16.0 * pow(max(0.0, length(q * v2(3.0 - cWidth*3.0 + q.y*1.5, 0.75)) - n * max(0.0, q.y + 0.25)), 1.2);
float c1 = n * c * (1.5 - pow((2.50 / cRange)*pin.uv.y, 4.0));
c1 = clamp(c1, 0.0, 1.0);
float3 col = v3(1.5*c1, 1.5*c1*c1*c1, c1*c1*c1*c1*c1);
float a = c * (1.0 - pow(pin.uv.y, 3.0));
float3 finalColor = lerp(v3(0.0), col, a);
float gray = rgb2gray(finalColor);
pout.color = lerp(v3(gray), finalColor, cColor);
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
