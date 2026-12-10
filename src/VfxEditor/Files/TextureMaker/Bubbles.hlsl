uniform bool cToonEnable;
uniform float cToonDark;
uniform float cToonLight;
uniform float cRadius;
uniform float cWidth;
uniform float cThickness;
uniform float cColor;
uniform float cBubblesVariation;
#define TAU 6.28318530718
#define CLR v3(0.388, 0.843, 0.976)
#define ROWS 9
#define COLS1 20
#define initialRad1 0.125
#define waveCenter1 0.41
#define waveWidth1 0.2
#define es1 0.01
#define dotRad1(x) TAU*x/float(COLS1)*0.4
#define COLS2 12
#define es2 4.0/resolution.y
#define initialRad2 0.175
#define waveCenter2 0.4325
#define waveWidth2 0.205
#define dotRad2(x) TAU*x/float(COLS2)*0.25
#define colDelta PI/float(COLS2)
float remap(float value, float minValue, float maxValue) {
  return clamp((value - minValue) / (maxValue - minValue), 0.0, 1.0);
}
float calcRowRad1(int rowNum) {
  float rad = initialRad1;
  rad += max(0.0, sin(time*3.0)) * step(0.0, cos(time*3.0)) * 0.0705;
  for (int i=0; i<ROWS; i++) {
    if (i >= rowNum) break;
    rad += dotRad1(rad) * 2.0;
  }
  return rad;
}
float calcRowRad2(int rowNum) {
  float rad = initialRad2;
  rad += max(0.0, sin(time*4.0)) * step(0.0, cos(time*4.0)) * 0.066;
  for (int i=0; i<ROWS; i++) {
    if (i >= rowNum) break;
    rad += dotRad2(rad) * 1.33;
  }
  return rad;
}
float clr1(float2 st) {
  float clr = 0.0;
  float colStep = TAU/float(COLS1);
  for (int j=0; j<ROWS; j++) {
    float rowRad = calcRowRad1(j);
    for (int i=0; i<COLS1; i++) {
      float2 dotCenter = mul(rotate2d(float(i) * colStep + (colStep * 0.5 * gmod(float(j), 2.0))), v2(rowRad, 0.0));
      float dotRad = dotRad1(rowRad);
      float dotClr = 1.0 - smoothstep(dotRad - es1, dotRad, length(st - dotCenter));
      float thickness = pow(remap(abs(length(dotCenter) - waveCenter1 * cRadius), 0.0, waveWidth1 * cWidth), 1.25*cThickness);
      dotClr *= smoothstep(dotRad * thickness - es1, dotRad * thickness, length(st - dotCenter));
      dotClr *= step(es1, 1.0 - thickness);
      clr += dotClr;
    }
  }
  return clr;
}
float clr2(float r, float a) {
  float2 st = v2(r*cos(a), r*sin(a));
  float clr = 0.0;
  for (int j=0; j<ROWS; j++) {
    float rowRad = calcRowRad2(j);
    float2 dotCenter = mul(rotate2d(colDelta * gmod(float(j), 2.0)), v2(rowRad, 0.0));
    float dotRad = dotRad2(rowRad);
    float dotClr = smoothstep(dotRad, dotRad - es2, length(st - dotCenter));
    float thickness = pow(remap(abs(length(dotCenter) - waveCenter2*cRadius), 0.0, waveWidth2*cWidth), 1.25*cThickness);
    dotClr *= smoothstep(dotRad * thickness - es2, dotRad * thickness, length(st - dotCenter));
    dotClr *= step(es2, 1.0 - thickness);
    clr += dotClr;
  }
  return clr;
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
if (cBubblesVariation >= 2.0) {
  float delta = colDelta*2.0;
  float l = length(pin.position);
  float a = gmod(gatan(pin.position.x, pin.position.y), delta) - delta/4.0;
  float c= clr2(l,a);
  pout.color = c * lerp(v3(1.0), CLR, cColor);
}
else {
  float c = clr1(pin.position);
  pout.color = c * lerp(v3(1.0), CLR, cColor);
}
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
