Shader "MassiveArmy/Survival farm fields"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry+10" }
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            Cull Off ZWrite On ZTest LEqual
            Offset -1,-2
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 4.5
            #include "UnityCG.cginc"
            #include "ArtLighting.hlsl"

            struct Attributes { float4 vertex:POSITION; float3 normal:NORMAL; float4 field:TEXCOORD0; };
            struct Varyings { float4 position:SV_POSITION; float3 normal:TEXCOORD0; float4 field:TEXCOORD1; };
            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.position=UnityObjectToClipPos(input.vertex);
                output.normal=UnityObjectToWorldNormal(input.normal);
                output.field=input.field;
                return output;
            }

            float Rows(float coordinate,float width)
            {
                float wave=.5+.5*cos(6.2831853*coordinate/width);
                return lerp(wave,.5,saturate(fwidth(coordinate)/width));
            }
            float4 Frag(Varyings input):SV_Target
            {
                float2 metres=input.field.xy;
                int kind=(int)(input.field.z+.5);
                float3 soil=float3(.23,.145,.071);
                float3 crop=float3(.61,.47,.19);
                float pattern=Rows(metres.x,2.1);
                if(kind==1)
                {
                    crop=float3(.22,.39,.12);
                    pattern=Rows(metres.x,2.8)*Rows(metres.y,2.4)*.35+Rows(metres.x,2.8)*.65;
                }
                else if(kind==2)
                {
                    soil=float3(.26,.32,.14);
                    crop=float3(.40,.49,.24);
                    pattern=.48+sin(metres.x*.08+sin(metres.y*.1))*.19;
                }
                else if(kind==3)
                {
                    soil=float3(.34,.30,.13);
                    crop=float3(.14,.29,.10);
                    pattern=pow(Rows(metres.x,8)*Rows(metres.y,8),3);
                }
                else if(kind==4)
                {
                    soil=float3(.37,.33,.16);
                    crop=float3(.61,.59,.31);
                    pattern=Rows(metres.x+sin(metres.y*.055),5);
                }
                float headland=smoothstep(.55,2.7,input.field.w);
                float3 colour=lerp(soil*1.17,lerp(soil,crop,.22+pattern*.72),headland);
                return float4(colour*max(.3,ArmyDiffuse(normalize(input.normal))),1);
            }
            ENDHLSL
        }
    }
}
