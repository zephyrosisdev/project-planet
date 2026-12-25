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
            #pragma multi_compile_fragment DIRECTIONAL_SHADOW_LOW DIRECTIONAL_SHADOW_MEDIUM DIRECTIONAL_SHADOW_HIGH
            #pragma multi_compile_fragment USE_FPTL_LIGHTLIST USE_CLUSTERED_LIGHTLIST
            #if defined(SHADER_STAGE_VERTEX)
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
            #else
            #include "PlanetObjectLighting.hlsl"
            #endif

            struct Varyings { float4 position:SV_POSITION; float3 normal:TEXCOORD0; float4 field:TEXCOORD1; float3 world:TEXCOORD2; };
            #if defined(SHADER_STAGE_VERTEX)
            struct Attributes { float3 vertex:POSITION; float3 normal:NORMAL; float4 field:TEXCOORD0; };
            Varyings Vert(Attributes input)
            {
                Varyings output;
                float3 world=TransformObjectToWorld(input.vertex);
                output.position=TransformWorldToHClip(world);
                output.world=GetAbsolutePositionWS(world);
                output.normal=TransformObjectToWorldNormal(input.normal);
                output.field=input.field;
                return output;
            }
            #else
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
                return float4(PlanetObjectLight(input.position,input.world,input.normal,colour,.16,0),1);
            }
            #endif
            ENDHLSL
        }
    }
}
