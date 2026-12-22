// Places the square as the game does for a skinned model, and reads a bone as a clock: the model lists
// three bones, 0 the one it hangs on, 1 n_root, 2 n_throw. An animation turns n_throw once around the upright axis while it
// plays; how far it is from n_root goes to the picture as COLOR.a, 0 to 1. In every other animation it rests at 0.

struct Joint { float3 x, y, z, at; };
StructuredBuffer<Joint> g_JointMatrixArray : register(t0);
cbuffer g_CameraParameter : register(b0) { float4 cam[59]; }; // rows 22 to 25: view times projection

struct Input {
    float3 pos : POSITION; float4 color : COLOR0; float4 normal : NORMAL; float4 uv : TEXCOORD0; float4 binormal : BINORMAL;
    uint4 weight : BLENDWEIGHT; uint4 bone : BLENDINDICES; uint instance : SV_InstanceID; uint vertex : SV_VertexID;
};
struct Output { float4 pos : SV_POSITION; float4 color : COLOR0; float4 uv : TEXCOORD0; };

Output VS(Input i) {
    float3 p = 0;
    for (int k = 0; k < 4; k++) {
        Joint j = g_JointMatrixArray[i.bone[k] & 255];
        p += (j.x * i.pos.x + j.y * i.pos.y + j.z * i.pos.z + j.at) * ((i.weight[k] & 255) / 255.0);
    }
    Output o;
    float4 place = float4(p, 1);
    o.pos = float4(dot(cam[22], place), dot(cam[23], place), dot(cam[24], place), dot(cam[25], place));

    Joint root = g_JointMatrixArray[1], hand = g_JointMatrixArray[2];
    float turned = atan2(-dot(hand.x, root.z), dot(hand.x, root.x)) / 6.2831853; // -0.5 to 0.5
    if (turned < -0.03) turned += 1; // a hair before nothing stays nothing
    o.color = float4(i.color.rgb, saturate(turned / 0.95));
    o.uv = i.uv;
    return o;
}
