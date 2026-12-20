Shader "MassiveArmy/Navigation hologram"
{
    Properties
    {
        [HDR] _Tint ("Primary colour", Color) = (0.12,0.85,1,0.8)
        [HDR] _Secondary ("Scan colour", Color) = (0.36,0.82,1,1)
        _Projection ("Half width, height, reveal, emission", Vector) = (1.3,1.6,1,2)
        _Pulse ("Pulse strength", Range(0,1)) = 0
        _Grid ("Table grid", Range(0,1)) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent+10" "RenderType"="Transparent" }
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            Cull Off ZWrite Off ZTest LEqual Blend SrcAlpha One
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "UnityCG.cginc"
            #include "NavigationGlobe.hlsl"
            float4 _Tint, _Secondary, _Projection, _GlobeProjection;
            float4x4 _ObjectToTable;
            float _Pulse, _Grid;
            struct Input { float4 vertex:POSITION; float3 normal:NORMAL; };
            struct Varying
            {
                float4 position:SV_POSITION;
                float3 table:TEXCOORD0;
                float2 rim:TEXCOORD1;
            };

            float GlitchBand(float height)
            {
                float cycle = _Time.y * .65;
                float phase = frac(cycle);
                float burst = smoothstep(0,.015,phase) * (1 - smoothstep(.065,.10,phase));
                float centre = .09 + .46 * frac(floor(cycle) * .618);
                return burst * (1 - smoothstep(.025,.095,abs(height - centre - phase)));
            }

            Varying Vert(Input input)
            {
                if (_GlobeProjection.w > 1)
                {
                    const float markerRadius = .564;
                    float3 radial = normalize(input.normal);
                    float3 displayed = RemapGlobeDirection(radial,_GlobeProjection.xyz,_GlobeProjection.w);
                    float3 offset = input.vertex.xyz - radial * markerRadius;
                    // Collapse markers outside the magnified hemisphere.
                    input.vertex.xyz = displayed * markerRadius;
                    if (dot(displayed,_GlobeProjection.xyz) > 0)
                        input.vertex.xyz += offset - displayed * dot(offset,displayed);
                    input.normal = displayed;
                }
                Varying output;
                output.position = UnityObjectToClipPos(input.vertex);
                output.table = mul(_ObjectToTable,input.vertex).xyz;
                float3 view = normalize(ObjSpaceViewDir(input.vertex));
                float3 normal = input.normal + float3(0,.0001,0);
                output.rim.x = 1 - abs(dot(view,normalize(normal)));
                output.rim.y = mul((float3x3)UNITY_MATRIX_V, UnityObjectToWorldNormal(normal)).x;
                float jitter = .009 * GlitchBand(output.table.y) * sin(_Time.y * 97) * (1 - _Grid);
                output.position.x += UNITY_MATRIX_P[0][0] * jitter;
                return output;
            }
            float4 Frag(Varying input):SV_Target
            {
                float3 p = input.table;
                clip(_Projection.x - max(abs(p.x),abs(p.z)));
                clip(p.y + .015);
                clip(_Projection.y * _Projection.z - p.y);
                float scan = .5 + .5 * sin(p.y * 130 - _Time.y * 7);
                float noise = frac(sin(dot(floor(p * 47),float3(12.9898,78.233,41.313))) * 43758.5453);
                float pulse = 1 + _Pulse * (.2 + .2 * sin(_Time.y * 5));
                float edge = saturate(input.rim.x);
                float gradient = lerp(1,.76,saturate(p.y / _Projection.y));
                float flicker = .97 + .03 * sin(_Time.y * 31 + p.y * 10);
                float2 cell = p.xz * 8;
                float2 grid = abs(frac(cell - .5) - .5) / max(fwidth(cell),.001);
                float lines = 1 - saturate(min(grid.x, grid.y));
                float gridAlpha = lerp(1,.4 + .6 * lines,_Grid);
                float glitch = GlitchBand(p.y);
                // Offset the red and blue response across the rim and the glitching scan band.
                float fringe = edge * input.rim.y * (.065 + .14 * glitch);
                float3 tint = lerp(_Tint.rgb,_Secondary.rgb,scan*.23) +
                    float3(max(fringe,0),0,max(-fringe,0));
                return float4(tint *
                    _Projection.w * (.37 + .36 * edge + .15 * scan + .12 * noise) * pulse * gradient * flicker,
                    _Tint.a * (.45 + .55 * edge) * gridAlpha * saturate(_Projection.z * 4) * (1 - .14 * glitch));
            }
            ENDHLSL
        }
    }
}
