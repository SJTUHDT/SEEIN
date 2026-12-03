sampler2D image : register(s0);
float3 row0 : register(c0);
float3 row1 : register(c1);
float3 row2 : register(c2);
float3 bias : register(c3);
float4 main(float2 uv : TEXCOORD) : COLOR {
    float4 pixel=tex2D(image,uv);
    float3 rgb=pixel.rgb/max(pixel.a,0.0001);
    return float4(saturate(float3(dot(rgb,row0),dot(rgb,row1),dot(rgb,row2))+bias)*pixel.a,pixel.a);
}
