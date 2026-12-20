Shader "MassiveArmy/Navigation planet preview"
{
    Properties
    {
        [NoScaleOffset] _PreviewSurface ("Selected planet surface", 2DArray) = "" {}
        [NoScaleOffset] _SurfaceAlbedo ("Terrain albedo layers", 2DArray) = "" {}
        [NoScaleOffset] _SurfaceData ("Terrain normal, height and roughness layers", 2DArray) = "" {}
        _PreviewOceanColour ("Ocean colour", Vector) = (0, 0, 0, 1)
        _PreviewReveal ("Reveal", Float) = 1
    }
    SubShader
    {
        Tags { "Queue"="Transparent+9" "RenderType"="Transparent" }
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            Cull Back ZWrite On ZTest LEqual
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_local _ PLANET_TERRAIN_EDITS PLANET_SINGLE_CRATER
            #include "UnityCG.cginc"
            #include "NavigationGlobe.hlsl"
            #define PLANET_SPECIALIZE_TERRAIN 1
            #include "PlanetSurface.hlsl"
            #if !defined(SHADER_STAGE_VERTEX)
            #include "PlanetTerrainSurface.hlsl"
            #endif

            Texture2DArray<float4> _PreviewSurface;
            SamplerState sampler_PreviewSurface;
            float4 _PreviewOceanColour, _GlobeProjection;
            float _PreviewReveal;

            struct Varying
            {
                float4 position : SV_POSITION;
                float3 local : TEXCOORD0;
                float3 view : TEXCOORD1;
            };

            Varying Vert(float4 position : POSITION)
            {
                Varying output;
                output.position = UnityObjectToClipPos(position);
                output.local = position.xyz;
                output.view = ObjSpaceViewDir(position);
                return output;
            }

            #if !defined(SHADER_STAGE_VERTEX)
            float4 Frag(Varying input) : SV_Target
            {
                float3 direction = normalize(input.local);
                float2 encoded = PlanetEncode(direction);
                float4 surface = _PreviewSurface.SampleLevel(sampler_PreviewSurface,
                    float3((float2(frac(encoded.x),encoded.y) * 128 + 1) / 130,floor(encoded.x)),0);
                [branch] if (_GlobeProjection.w > 1)
                {
                    // Intersect the smooth globe before magnifying the local patch.
                    float3 eye = input.local + input.view;
                    float3 ray = -normalize(input.view);
                    float along = -dot(eye,ray);
                    float3 across = eye + ray * along;
                    float distance = along - sqrt(max(0,.25 - dot(across,across)));
                    float3 projected = normalize(eye + ray * distance);
                    direction = RemapGlobeDirection(projected,_GlobeProjection.xyz,rcp(_GlobeProjection.w));
                    float height = PlanetHeight(direction);
                    float3 dx = ddx(direction) * _PlanetRadius + direction * ddx(height);
                    float3 dy = ddy(direction) * _PlanetRadius + direction * ddy(height);
                    float3 geometric = cross(dx,dy);
                    geometric *= dot(geometric,direction) < 0 ? -1 : 1;
                    surface = float4(geometric,height);
                }
                float aboveOcean = surface.w - _PlanetOcean;
                float shoreWidth = max(.02,fwidth(aboveOcean));
                float3 normal = direction;
                float3 colour = _PreviewOceanColour.rgb;
                // Keep the shared material evaluator's screen derivatives valid at the shoreline.
                [flatten] if (aboveOcean >= -shoreWidth)
                {
                    float3 geometric = dot(surface.xyz,surface.xyz) > 1e-8 ? normalize(surface.xyz) : direction;
                    float roughness;
                    float3 terrainNormal;
                    float3 terrain = EvaluatePlanetTerrain(direction,surface.w,geometric,
                        direction * (_PlanetRadius + surface.w),terrainNormal,roughness);
                    float land = smoothstep(-shoreWidth,shoreWidth,aboveOcean);
                    colour = lerp(colour,terrain,land);
                    normal = normalize(lerp(direction,terrainNormal,land));
                }
                float facing = saturate(dot(direction,normalize(input.view)));
                float3 viewNormal = mul((float3x3)UNITY_MATRIX_V,UnityObjectToWorldNormal(normal));
                float light = .54 + .46 * saturate(dot(viewNormal,float3(-.35,.72,.60)));
                float rim = (1 - facing) * (1 - facing);
                return float4((colour * light + .035 * rim) * saturate(_PreviewReveal * 3),1);
            }
            #endif
            ENDHLSL
        }
    }
}
