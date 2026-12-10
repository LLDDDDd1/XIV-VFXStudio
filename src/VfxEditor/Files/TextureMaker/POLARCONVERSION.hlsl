float2 cartesian(float2 coords) {
  return coords - v2(0.5);
}
float2 cartToPolar(float2 coords) {
  float mag = length(coords) / 0.5;
  if (mag > 1.0) return v2(0.0);
  mag = clamp(mag, 0.0, 1.0);
  float angle = gatan(coords.y, coords.x);
  if (angle < 0.0) angle += 6.28318530718;
  angle /= 6.28318530718;
  return v2(angle, mag);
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
float2 coords = pin.uv - v2(0.5); 
float mag = length(coords) * 2.0; 
if (mag > 1.0) {
  pout.color = v3(0.0);
} else {
  mag = clamp(mag, 0.0, 1.0);
  float angle = gatan(coords.y, coords.x);
  angle -= 1.57079632679;
  if (angle < 0.0) angle += 6.28318530718;
  angle /= 6.28318530718;
  float4 c = SAMPLE(tDiffuse, v2(angle, mag));
  pout.color = c.rgb;
}
Out = v4(pout.color, pout.opacity);
}
