Shader "MassiveArmy/Navigation table lines"
{
    Properties
    {
        _ChartLimits ("Half width, height, reveal", Vector) = (1.3,1.65,1,0)
    }
    SubShader
    {
        Tags { "Queue"="Transparent+12" "RenderType"="Transparent" }
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            Cull Off ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "UnityCG.cginc"

            float4 _ChartLimits;
            struct Input { float4 position:POSITION; float4 opposite:TEXCOORD0; float4 colour:COLOR; };
            struct Varying { float4 position:SV_POSITION; float3 table:TEXCOORD0; float4 colour:COLOR; };

            Varying Vert(Input input)
            {
                Varying output;
                output.table = input.position.xyz;
                output.colour = input.colour;
                float4 a = UnityObjectToClipPos(input.position);
                float4 b = UnityObjectToClipPos(float4(input.opposite.xyz,1));
                float2 delta = (b.xy * a.w - a.xy * b.w) * _ScreenParams.xy;
                float2 perpendicular = float2(-delta.y,delta.x) / max(length(delta),.001);
                // Expand each segment in screen pixels, including when the table is viewed edge-on.
                a.xy += perpendicular * input.opposite.w * 2 / _ScreenParams.xy * a.w;
                output.position = a;
                return output;
            }

            float4 Frag(Varying input):SV_Target
            {
                clip(_ChartLimits.x - max(abs(input.table.x),abs(input.table.z)));
                clip(_ChartLimits.y * _ChartLimits.z - input.table.y);
                return float4(input.colour.rgb * 1.7, input.colour.a * saturate(_ChartLimits.z * 4));
            }
            ENDHLSL
        }
    }
}
