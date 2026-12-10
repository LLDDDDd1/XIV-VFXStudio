uniform float cHeightScale;

void effect() {
PSInput pin;
  pin.position = (Frag.xy * 2.0 - resolution) / min(resolution.x, resolution.y);
  pin.mouse = v2(mouse.x * 2.0 - 1.0, -mouse.y * 2.0 + 1.0);
  pin.coord = Frag.xy;
  pin.uv = Frag.xy / resolution;
  PSOutput pout;
  pout.color = v3(0.0);
  pout.opacity = 1.0;
float3 vPixelSize = v3(1.0 / resolution.x, 0.0, -1.0 / resolution.x);
float h00 = SAMPLE(tDiffuse, pin.uv + vPixelSize.zz ).r;
float h10 = SAMPLE(tDiffuse, pin.uv + vPixelSize.yz ).r;
float h20 = SAMPLE(tDiffuse, pin.uv + vPixelSize.xz ).r;
float h01 = SAMPLE(tDiffuse, pin.uv + vPixelSize.zy ).r;
float h21 = SAMPLE(tDiffuse, pin.uv + vPixelSize.xy ).r;
float h02 = SAMPLE(tDiffuse, pin.uv + vPixelSize.zx ).r;
float h12 = SAMPLE(tDiffuse, pin.uv + vPixelSize.yx ).r;
float h22 = SAMPLE(tDiffuse, pin.uv + vPixelSize.xx ).r;
float Gx = h00 - h20 + 2.0 * h01 - 2.0 * h21 + h02 - h22;
float Gy = h00 + 2.0 * h10 + h20 - h02 - 2.0 * h12 - h22;
float Gz = 0.5 * sqrt( 1.0 - Gx * Gx - Gy * Gy );
float3 n = normalize( v3( cHeightScale * Gx, cHeightScale * Gy, Gz ) );
pout.color = n*0.5 + 0.5;
Out = v4(pout.color, pout.opacity);
}
