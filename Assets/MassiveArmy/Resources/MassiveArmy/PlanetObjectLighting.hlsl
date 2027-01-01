#ifndef MASSIVE_PLANET_OBJECT_LIGHTING
#define MASSIVE_PLANET_OBJECT_LIGHTING
#define SCREEN_SPACE_SHADOWS_OFF
#define PUNCTUAL_SHADOW_LOW
#define AREA_SHADOW_MEDIUM
#define _DISABLE_DECALS
#define _DISABLE_SSR
#define SHADERPASS SHADERPASS_FORWARD
#define HAS_LIGHTLOOP
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
#include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
#include "Packages/com.unity.render-pipelines.high-definition/Runtime/RenderPipeline/ShaderPass/FragInputs.hlsl"
#include "Packages/com.unity.render-pipelines.high-definition/Runtime/RenderPipeline/ShaderPass/ShaderPass.cs.hlsl"
#include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Lit/LitProperties.hlsl"
#include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Material.hlsl"
#include "Packages/com.unity.render-pipelines.high-definition/Runtime/Lighting/Lighting.hlsl"
#include "Packages/com.unity.render-pipelines.high-definition/Runtime/Lighting/LightLoop/LightLoopDef.hlsl"
#include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Lit/Lit.hlsl"
#include "Packages/com.unity.render-pipelines.high-definition/Runtime/Lighting/LightLoop/LightLoop.hlsl"
#include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/BuiltinUtilities.hlsl"
#include "PlanetRadiance.hlsl"
#include "PlanetSkyFill.hlsl"

float3 PlanetObjectLight(float4 pixel,float3 world,float3 normal,float3 albedo,float smoothness,float3 emission,float skyScale=1,float metallic=0)
{
    float3 rws=GetCameraRelativePositionWS(world);
    float3 view=PlanetSafeDirection(GetWorldSpaceNormalizeViewDir(rws),float3(0,0,1));
    normal=PlanetSafeDirection(normal,float3(0,1,0));
    float eyeDepth=LinearEyeDepth(pixel.z,_ZBufferParams);
    if(!isfinite(eyeDepth))eyeDepth=length(rws);
    PositionInputs position=GetPositionInput(pixel.xy,_ScreenSize.zw,pixel.z,eyeDepth,rws,uint2(pixel.xy)/GetTileSize());
    SurfaceData surface;
    ZERO_INITIALIZE(SurfaceData,surface);
    surface.materialFeatures=MATERIALFEATUREFLAGS_LIT_STANDARD;
    surface.baseColor=albedo;
    surface.metallic=metallic;
    surface.normalWS=surface.geomNormalWS=normal;
    surface.tangentWS=normalize(cross(abs(normal.y)>.95?float3(1,0,0):float3(0,1,0),normal));
    surface.perceptualSmoothness=smoothness;
    surface.ambientOcclusion=surface.specularOcclusion=1;
    BuiltinData builtin;
    InitBuiltinData(position,1,normal,-normal,0,0,builtin);
    builtin.renderingLayers=1u;
    PostInitBuiltinData(view,position,surface,builtin);
    BSDFData bsdf=ConvertSurfaceDataToBSDFData(pixel.xy,surface);
    PreLightData prelight=GetPreLightData(view,position,bsdf);
    LightLoopOutput lighting;
    LightLoop(view,position,prelight,bsdf,builtin,LIGHT_FEATURE_MASK_FLAGS_OPAQUE,lighting);
    float3 exposed=(lighting.diffuseLighting+lighting.specularLighting+emission+PlanetSkyFill(albedo,normal)*skyScale)*GetCurrentExposureMultiplier();
    return PlanetSafeRadiance(exposed,albedo*.035);
}
#endif
