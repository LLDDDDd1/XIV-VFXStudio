uniform bool cToonEnable;
uniform float cToonDark;
uniform float cToonLight;
uniform float cDensity;
uniform float cScale;
uniform float cIntensity;
uniform float cTrabeculumVariation;
uniform float cCameraTilt;
uniform float cCameraPan;
uniform float cColor;
static const float3 skyColor = 0.*v3(.7,.8,1.); const float skyTrsp = .5;
static float grad = .2/2., scale = 5., thresh = .5;
float3 hash13(float n) {
    return frac(sin(n+v3(0.,12.345,124))*43758.5453);
}
float hash31(float3 n) {
    return rand(n.x+10.*n.y+100.*n.z);
}
float3 hash33(float3 n) {
    return hash13(n.x+10.*n.y+100.*n.z);
}
float4 worley(float3 p) {
    float4 d = v4(1e15);
    float3 ip = floor(p);
    for (float i=-1.;i<2.; i++) {
        for (float j=-1.;j<2.;j++) {
            for (float k=-1.;k<2.;k++) {
                float3 p0 = ip + v3(i,j,k);
                float3 c  = hash33(p0)+p0-p;
                float d0 = dot(c,c);
                if      (d0<d.x) { d.yzw = d.xyz; d.x=d0; }
                else if (d0<d.y) { d.zw  = d.yz;  d.y=d0; }
                else if (d0<d.z) { d.w   = d.z;   d.z=d0; }
                else if (d0<d.w) {                d.w=d0; }
            }
        }
    }
    return sqrt(d);
}
float tweaknoise(float3 p, bool step) {
    float d1 = smoothstep(grad/2., -grad/2., length(p)-.5);
    float d2 = smoothstep(grad/1., -grad/1., abs(p.z)-.5);
    float d= d1;
    if (cTrabeculumVariation <= .0) d = (1.-d1)*d2;
    if (cTrabeculumVariation >= 2.) d = d2;
    if (d < .5) return 0.;
    grad=.8;
    scale = lerp(2.,10.,cScale);
    thresh = .5+.5*(cos(.5*time)+.36*cos(.5*3.*time))/1.36;
    float4 w = scale*worley(scale*p-v3(0.,0.,3.*time));
    float v = 1.-1./(1./(w.z-w.x)+1./(w.a-w.x));
    if (cIntensity < 1.) {
        return v*d*cIntensity;
    } else {
        return smoothstep(thresh-grad/2., thresh+grad/2., v*d);
    }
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
float2 camctrl = v2(cCameraPan, cCameraTilt);
if (camctrl.x+camctrl.y == 0.) camctrl.xy = v2(0.5);
float theta = (camctrl.x*2.-1.)*PI;
float phi = (camctrl.y-.5)*PI;
float t=3.*time, B=.07; theta += B*cos(t); phi += B*sin(t);
float3 cameraPos = v3(sin(theta)*cos(phi), sin(phi), cos(theta)*cos(phi));
float3 cameraTarget = v3(0.);
float3 ww = normalize(cameraPos - cameraTarget);
float3 uu = normalize(cross(v3(0.,1.,0.), ww));
float3 vv = normalize(cross(ww,uu));
float2 q = 2.*(pin.uv - v2(.5,.5));
float3 rayDir = normalize(q.x*uu + q.y*vv - 1.5*ww);
float3 col = v3(0.);
float transp=1., epsC = .01/2.;
float l = .5;
float density = cDensity * 200.;
float3 p = cameraPos + l*rayDir, p_=p;
for (int i=0; i<200; i++) {
    if (float(i)>=density) break;
    float Aloc = tweaknoise(p,true);
    if (Aloc>0.01) {
        float a = 2.*PI*float(i)/density;
        float3 c = .5+.5*cos(a+v3(0.,2.*PI/3.,-2.*PI/3.)+time);
        col += transp*c*Aloc;
        col = clamp(col, 0., 1.);
        transp *= 1.-Aloc;
        if (transp<.001) break;
    }
    p += epsC*rayDir;
}
float3 rgb = col+transp*skyColor;
float3 gray = v3(rgb2gray(rgb));
pout.color = lerp(gray, rgb, cColor);
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
