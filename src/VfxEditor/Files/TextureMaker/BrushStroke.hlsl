uniform bool cToonEnable;
uniform float cToonDark;
uniform float cToonLight;
uniform float cWidth;
uniform float cStrength;
uniform float cAlpha;
uniform float cAmplitude;
uniform float cAngle;
uniform float cBrushStrokeX1;
uniform float cBrushStrokeY1;
uniform float cBrushStrokeX2;
uniform float cBrushStrokeY2;
uniform float cColor;
float nsin(float a) { return 0.5+0.5*sin(a); }
float ncos(float a) { return 0.5+0.5*cos(a); }
float opS(float d2, float d1) { return max(-d1,d2); }
float brushRand(float2 co) { return rand(co); }
float brushRand(float n) { return rand3(n); }
float dtoa(float d, float amount) { return clamp(1.0 / (clamp(d, 1.0/amount, 1.0)*amount), 0.0, 1.0); }
float sdAxisAlignedRect(float2 uv, float2 tl, float2 br) {
  float2 d = max(tl-uv, uv-br);
  return length(max(v2(0.0), d)) + min(0.0, max(d.x, d.y));
}
float smoothstep4(float e1, float e2, float e3, float e4, float val) {
  return min(smoothstep(e1,e2,val), 1.0 - smoothstep(e3,e4,val));
}
float2 brushHash(float2 p) { return iqhash2vec(p); }
float brushNoise(float2 p) {
  const float K1 = 0.366025404; 
  const float K2 = 0.211324865; 
  float2 i = floor(p + (p.x + p.y) * K1);
  float2 a = p - i + (i.x + i.y) * K2;
  float2 o = (a.x > a.y) ? v2(1.0, 0.0) : v2(0.0, 1.0); 
  float2 b = a - o + K2;
  float2 c = a - 1.0 + 2.0 * K2;
  float3 h = max(0.5 - v3(dot(a,a), dot(b,b), dot(c,c)), 0.0);
  float3 n = h*h*h*h*v3(dot(a, brushHash(i+0.0)), dot(b, brushHash(i+o)), dot(c, brushHash(i+1.0)));
  return dot(n, v3(70.0));
}
float brushNoise01(float2 p) {
  return clamp((brushNoise(p) + 0.5) * 0.5, 0.0, 1.0);
}
float3 colorAxisAlignedBrushStroke(float2 uv, float2 uvPaper, float3 inpColor, float4 brushColor, float2 p1, float2 p2) {
  float2 posInLine = smoothstep(p1, p2, uv); 
  float wobbleAmplitude = cAmplitude;
  uv.x += sin(posInLine.y * PI2 * cAngle) * wobbleAmplitude;
  float d = sdAxisAlignedRect(uv, p1, v2(p1.x, p2.y));
  d -= abs(p1.x - p2.x) * 0.5; 
  posInLine = pow(posInLine, v2((nsin(time*0.5) * 2.0) + 0.3));
  float strokeStrength = dtoa(d, 100.0);
  float strokeAlpha = 0.0
    + brushNoise01((p2-uv) * v2(min(resolution.y,resolution.x)*0.25, 1.0)) 
    + brushNoise01((p2-uv) * v2(79.0, 1.0)) 
    + brushNoise01((p2-uv) * v2(14.0, 1.0)) 
    ;
  strokeAlpha *= cAlpha;
  strokeAlpha = strokeAlpha * strokeStrength;
  strokeAlpha = strokeAlpha - (1.0 - posInLine.y);
  strokeAlpha = (1.0 - posInLine.y) - (strokeAlpha * (1.0 - posInLine.y));
  float inkOpacity = 0.85 * cStrength;
  float fillAlpha = (dtoa(abs(d), 90.0) * (1.0 - inkOpacity)) + inkOpacity;
  float amt = 140.0 + (brushRand(uvPaper.y) * 1.0) + (brushRand(uvPaper.x) * 1.0);
  float alpha = fillAlpha * strokeAlpha * brushColor.a * dtoa(d, amt);
  alpha = clamp(alpha, 0.0, 1.0);
  return lerp(inpColor, brushColor.rgb, alpha);
}
float3 colorBrushStroke(float2 uv, float3 inpColor, float4 brushColor, float2 p1, float2 p2, float lineWidth) {
  float2 rectDimensions = p2 - p1;
  float angle = gatan(rectDimensions.x, rectDimensions.y);
  float2x2 rotMat = rotate2d(-angle);
  p1 = mul(rotMat, p1);
  p2 = mul(rotMat, p2);
  float halfLineWidth = lineWidth / 2.0;
  p1 -= halfLineWidth;
  p2 += halfLineWidth;
  float3 ret = colorAxisAlignedBrushStroke(mul(rotMat, uv), uv, inpColor, brushColor, p1, p2);
  return ret;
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
float3 color = v3(0.0);
float2 uv = pin.position;
float dist;
float3 brushColor = lerp(v3(1.0), v3(0.8, 0.1, 0.0), cColor);
color = colorBrushStroke(uv, color, v4(brushColor, 0.9),
  v2(cBrushStrokeX1, cBrushStrokeY1), v2(cBrushStrokeX2, cBrushStrokeY2), cWidth);
color.rgb += (brushRand(uv) - 0.5) * 0.08;
color.rgb = clamp(color.rgb, v3(0.0), v3(1.0));
pout.color = color;
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
