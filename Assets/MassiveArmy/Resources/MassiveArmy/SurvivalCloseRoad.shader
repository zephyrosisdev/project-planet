Shader "MassiveArmy/Survival close road"
{
    Properties { _RoadColour("Road colour",Color)=(.11,.11,.12,1) }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry+20" }
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            Cull Back ZWrite On ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha
            Offset -1,-2
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 4.5
            #include "UnityCG.cginc"
            #include "ArtLighting.hlsl"

            float4 _RoadColour, _RoadView, _RoadFade, _RoadNearFade;
            struct Vertex { float4 position:POSITION; float3 normal:NORMAL; };
            struct Varying { float4 position:SV_POSITION; float3 relative:TEXCOORD0; float3 normal:TEXCOORD1; };
            Varying Vert(Vertex input)
            {
                Varying output;
                output.position=UnityObjectToClipPos(input.position);
                output.relative=mul(unity_ObjectToWorld,input.position).xyz-_RoadView.xyz;
                output.normal=UnityObjectToWorldNormal(input.normal);
                return output;
            }
            float4 Frag(Varying input):SV_Target
            {
                float distance=length(input.relative);
                float fade=(1-smoothstep(_RoadFade.x,_RoadFade.y,distance))*
                    lerp(1,smoothstep(_RoadNearFade.x,max(_RoadNearFade.x+.01,_RoadNearFade.y),distance),_RoadNearFade.z);
                clip(fade-.002);
                return float4(_RoadColour.rgb*max(.28,ArmyDiffuse(normalize(input.normal))),fade);
            }
            ENDHLSL
        }
    }
}
