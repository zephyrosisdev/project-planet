            #ifdef PLANET_CBT
            #include "PlanetCbtTopology.hlsl"
            StructuredBuffer<uint2> _CbtTriangles;
            #endif
            uint _PlanetMeshRes,_OceanOnly;float _PlanetCameraAboveOcean;
            StructuredBuffer<float4> _PlanetPatches;
            StructuredBuffer<float> _PlanetPatchMorph;
            uint _PlanetPatchGrid;
            float3 _PlanetCenter;
            float _PlanetPrecisionEnabled;
            #include "PlanetPrecision.hlsl"
            #include "PlanetOcean.hlsl"
            float4 _TintOverride;
            float4x4 _PlanetVP;
            #include "CelestialWarp.hlsl"
            float4 _CelestialWarp;
            float3 _CelestialWarpEye,_CelestialBodyDepthShift;
            StructuredBuffer<float4> _BiomeColours;
            #if defined(PLANET_STREAMED)
            float3 StreamedParentPoint(uint face,float4 patch,float2 vertex){
                float2 uv=patch.xy+vertex*(patch.z/_PlanetPatchGrid);
                #ifdef PLANET_GPU_DOUBLE
                double2 exactUv=(double2)patch.xy+(double2)vertex*((double)patch.z*(double)(1.0/_PlanetPatchGrid));
                double3 direction=PlanetEditUnit((double3)PlanetN[face]+(double3)PlanetU[face]*exactUv.x+(double3)PlanetV[face]*exactUv.y);
                float height=PlanetHeight(direction);
                return (float3)(direction*((double)_PlanetRadius+height)-(double3)_PlanetObserverHigh-(double3)_PlanetObserverLow);
                #else
                float3 direction=PlanetDirection(face,uv);
                float height=PlanetHeight(direction);
                if(_PlanetPrecisionEnabled>.5)return StableCubeBase(face,uv,0)+direction*height;
                precise float3 relative=_PlanetCenter+direction*_PlanetRadius;
                return relative+direction*height;
                #endif
            }
            #endif
            struct Varying {float4 position:SV_POSITION;float3 direction:TEXCOORD0;float height:TEXCOORD1;float3 normal:TEXCOORD4;float3 world:TEXCOORD5;float oceanCrest:TEXCOORD6;
                #ifdef PLANET_CBT_DEBUG
                float3 barycentric:TEXCOORD2;float depth:TEXCOORD3;
                #endif
            };
            Varying Vert(uint id:SV_VertexID,uint instance:SV_InstanceID){
                float skirt=0;uint geometryFace=0;float2 geometryUv=0,geometryUvLow=0;
                #if defined(PLANET_STREAMED)
                float4 patch=_PlanetPatches[instance];uint n=_PlanetPatchGrid,cell=id/6,corner=id%6;
                const uint2 offsets[6]={uint2(0,0),uint2(1,0),uint2(1,1),uint2(0,0),uint2(1,1),uint2(0,1)};
                float2 patchVertex;
                if(cell<n*n)patchVertex=float2(cell%n,cell/n)+offsets[corner];
                else {uint edge=(cell-n*n)/n,segment=(cell-n*n)%n;uint2 offset=offsets[corner];
                    float along=segment+offset.x;patchVertex=edge==0?float2(along,0):edge==1?float2(n,along):edge==2?float2(n-along,n):float2(0,n-along);
                    // Overlapping radial skirts cover unequal LOD edges without changing surface samples.
                    float segmentMetres=_PlanetRadius*patch.z/n;
                    skirt=offset.y*(min(abs(_PlanetHeight)*2,segmentMetres*segmentMetres*PlanetReliefCurvature()*2)+_PlanetRadius*patch.z*patch.z/(n*n)+.5);}
                geometryFace=(uint)patch.w;geometryUv=patch.xy+patchVertex*(patch.z/n);
                #ifdef PLANET_GPU_DOUBLE
                double2 exactUv=(double2)patch.xy+(double2)patchVertex*((double)patch.z*(double)(1.0/n));
                geometryUvLow=(float2)(exactUv-(double2)geometryUv);
                #endif
                float3 d=PlanetDirection(geometryFace,geometryUv);
                #if defined(PLANET_SINGLE_CRATER) || defined(PLANET_TERRAIN_EDITS)
                // A neighbouring coarse edge may skip a crater bowl. Keep enough overlap for its full depth,
                // limited to patches intersecting the canonical edit cap rather than the whole planet.
                if(skirt>0&&_PlanetCraterCount>0&&dot(d,_PlanetEditCap.xyz)>=_PlanetEditCap.w-patch.z*2)skirt=max(skirt,100.0);
                #endif
                #elif defined(PLANET_CBT)
                uint2 leaf=_CbtTriangles[id/3];int2 a,b,c;CbtDecode(leaf.x,leaf.y,a,b,c);uint corner=id%3;float3 d=CbtDirection(leaf.x,corner==0?a:corner==1?b:c);
                #else
                uint n=_PlanetMeshRes,face=id/(n*n*6),cell=(id/6)%(n*n),corner=id%6;
                const uint2 offsets[6]={uint2(0,0),uint2(1,0),uint2(1,1),uint2(0,0),uint2(1,1),uint2(0,1)};
                float2 uv=(float2(cell%n,cell/n)+offsets[corner])*2/n-1;float3 d=PlanetDirection(face,uv);geometryFace=face;geometryUv=uv;
                #endif
                #ifdef PLANET_GPU_DOUBLE
                #if defined(PLANET_CBT) && !defined(PLANET_STREAMED)
                double3 exactDirection=PlanetEditUnit((double3)CbtCubeVertex(leaf.x,corner==0?a:corner==1?b:c));
                #else
                double3 exactDirection=PlanetEditUnit((double3)PlanetN[geometryFace]+(double3)PlanetU[geometryFace]*((double)geometryUv.x+(double)geometryUvLow.x)+(double3)PlanetV[geometryFace]*((double)geometryUv.y+(double)geometryUvLow.y));
                #endif
                d=(float3)exactDirection;
                float h=_OceanOnly!=0?_PlanetOcean:PlanetHeight(exactDirection);
                #else
                float h=_OceanOnly!=0?_PlanetOcean:PlanetHeight(d);
                #endif
                float3 oceanNormal=d,oceanOffset=0;float oceanCrest=0;float terrainHeight=h;
                if(_OceanOnly!=0){
                    #ifdef PLANET_GPU_DOUBLE
                    terrainHeight=PlanetHeight(exactDirection);
                    #else
                    terrainHeight=PlanetHeight(d);
                    #endif
                }
                if(_OceanOnly!=0&&_OceanWaves.x>0){
                    float depth=_PlanetOcean-terrainHeight;
                    #if defined(PLANET_CBT) && !defined(PLANET_STREAMED)
                    oceanOffset=OceanWave(PlanetRelativePoint(d,_PlanetOcean),d,depth,oceanNormal,oceanCrest);
                    #else
                    oceanOffset=OceanWave(StableCubeBase(geometryFace,geometryUv,geometryUvLow)+d*_PlanetOcean,d,depth,oceanNormal,oceanCrest);
                    #endif
                }
                // Cancel the planet-scale translation before adding small height
                // offsets; adding height to radius first discards fine elevation.
                precise float3 relativeBase=_PlanetCenter+d*_PlanetRadius;
                #if defined(PLANET_STREAMED) || !defined(PLANET_CBT)
                if(_PlanetPrecisionEnabled>.5)relativeBase=StableCubeBase(geometryFace,geometryUv,geometryUvLow);
                #endif
                #ifdef PLANET_GPU_DOUBLE
                // Keep deformation and observer cancellation together until the final cast.
                precise float3 displaced=(float3)(exactDirection*((double)_PlanetRadius+(double)h-(double)skirt)-(double3)_PlanetObserverHigh-(double3)_PlanetObserverLow);
                #else
                precise float3 displaced=relativeBase+d*(h-skirt);
                #endif
                #if defined(PLANET_STREAMED)
                // Parent cells use the lower-left to upper-right diagonal.
                // Every new edge or diagonal vertex begins at its parent midpoint.
                float2 parentVertex=floor(patchVertex*.5)*2;
                float2 odd=patchVertex-parentVertex;
                float morph=_PlanetPatchMorph[instance];
                [branch]if(_OceanOnly==0&&morph<1&&any(odd>0)){
                    float3 a=StreamedParentPoint(geometryFace,patch,parentVertex);
                    float3 b=StreamedParentPoint(geometryFace,patch,parentVertex+odd*2);
                    displaced=lerp((a+b)*.5-d*skirt,displaced,morph);
                }
                // Land and ocean must share the shoreline height even while
                // the land geometry is morphing, or the depth pass can open gaps.
                #endif
                displaced+=oceanOffset;
                Varying o;o.oceanCrest=oceanCrest;o.world=displaced;
                float3 display=_CelestialWarp.w>0?_CelestialWarpEye+CelestialWarpPosition(displaced-_CelestialWarpEye-_CelestialBodyDepthShift,_CelestialWarp):displaced;
                o.position=mul(_PlanetVP,float4(display,1));o.direction=d;o.height=terrainHeight;
                #ifdef PLANET_DEPTH_ONLY
                o.normal=0;
                #else
                #ifdef PLANET_GPU_DOUBLE
                o.normal=_OceanOnly!=0?oceanNormal:PlanetSurfaceNormal(exactDirection,h);
                #else
                o.normal=_OceanOnly!=0?oceanNormal:PlanetSurfaceNormal(d,h);
                #endif
                #endif
                #ifdef PLANET_CBT_DEBUG
                uint bary=id%3;o.barycentric=bary==0?float3(1,0,0):bary==1?float3(0,1,0):float3(0,0,1);
                #if defined(PLANET_STREAMED)
                o.depth=log2(2/patch.z)/20.0;
                #elif defined(PLANET_CBT)
                o.depth=firstbithigh(leaf.y)/14.0;
                #else
                o.depth=0;
                #endif
                #endif
                return o;}
