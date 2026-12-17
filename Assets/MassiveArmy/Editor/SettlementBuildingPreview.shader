Shader "Hidden/Project Planet/Settlement Building Preview"
{
    SubShader
    {
        Pass
        {
            CGPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "UnityCG.cginc"
            struct Input { float4 position : POSITION; float3 normal : NORMAL; fixed4 colour : COLOR; };
            struct Output { float4 position : SV_POSITION; fixed3 colour : COLOR; };
            Output Vert(Input input)
            {
                Output output;
                output.position = UnityObjectToClipPos(input.position);
                float light = .42 + .58 * saturate(dot(UnityObjectToWorldNormal(input.normal), float3(.39,.82,.42)));
                output.colour = input.colour.rgb * light;
                return output;
            }
            fixed4 Frag(Output input) : SV_Target { return fixed4(input.colour, 1); }
            ENDCG
        }
    }
}
