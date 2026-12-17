#ifndef SURVIVAL_INFRASTRUCTURE_INCLUDED
#define SURVIVAL_INFRASTRUCTURE_INCLUDED
TEXTURE2D(_SurvivalInfrastructure);
SAMPLER(sampler_SurvivalInfrastructure);
float4 _SurvivalInfrastructureLight; // xyz points from the body to its star; w scales emissive intensity
float _SurvivalInfrastructureWeight;
TEXTURE2D(_SurvivalRoadNear);
TEXTURE2D(_SurvivalRoadMiddle);
TEXTURE2D(_SurvivalRoadFar);
SAMPLER(sampler_SurvivalRoadNear);
float4 _SurvivalRoadOrigins[3],_SurvivalRoadRights[3],_SurvivalRoadForwards[3];
float3 _SurvivalRoadEye;
float _SurvivalRoadEnabled;

float2 SettlementRoadUV(int level,float3 world,float radiusScale)
{
    float4 origin=_SurvivalRoadOrigins[level];
    float3 delta=(world-origin.xyz)*(origin.w*radiusScale);
    return float2(dot(delta,_SurvivalRoadRights[level].xyz),dot(delta,_SurvivalRoadForwards[level].xyz))+.5;
}

float SettlementRoadTile(int level,float3 direction,float2 uv)
{
    float3 up=cross(_SurvivalRoadRights[level].xyz,_SurvivalRoadForwards[level].xyz);
    float edge=max(abs(uv.x-.5),abs(uv.y-.5));
    float valid=_SurvivalRoadOrigins[level].w>0&&dot(up,direction)>0&&edge<.5;
    return valid*(1-smoothstep(.39,.49,edge));
}

float3 SurvivalInfrastructure(float3 direction,float3 world,float height,inout float3 albedo,inout float roughness)
{
    float4 mask=0;
    if(_SurvivalInfrastructureWeight>0)
    {
        float2 uv=float2(atan2(direction.z,direction.x)*0.159154943+0.5,asin(clamp(direction.y,-1,1))*0.318309886+0.5);
        float2 dx=ddx(uv),dy=ddy(uv);
        dx.x-=round(dx.x);
        dy.x-=round(dy.x);
        mask=SAMPLE_TEXTURE2D_GRAD(_SurvivalInfrastructure,sampler_SurvivalInfrastructure,uv,dx,dy)*_SurvivalInfrastructureWeight;
    }
    float road=mask.g*.6;
    float coverage=0;
    if(_SurvivalRoadEnabled>0)
    {
        float scale=_PlanetRadius/max(1,_PlanetRadius+height);
        float2 farUV=SettlementRoadUV(2,world,scale),midUV=SettlementRoadUV(1,world,scale),nearUV=SettlementRoadUV(0,world,scale);
        float2 farDX=ddx(farUV),farDY=ddy(farUV),midDX=ddx(midUV),midDY=ddy(midUV),nearDX=ddx(nearUV),nearDY=ddy(nearUV);
        float distanceWeight=1-smoothstep(100000,108000,length(world-_SurvivalRoadEye));
        float farWeight=SettlementRoadTile(2,direction,farUV)*distanceWeight;
        float midWeight=SettlementRoadTile(1,direction,midUV)*distanceWeight;
        float nearWeight=SettlementRoadTile(0,direction,nearUV)*distanceWeight;
        coverage=saturate(farWeight+midWeight+nearWeight);
        if(farWeight>0 && midWeight<1 && nearWeight<1)
            road=lerp(road,SAMPLE_TEXTURE2D_GRAD(_SurvivalRoadFar,sampler_SurvivalRoadNear,farUV,farDX,farDY).r*.88,farWeight);
        if(midWeight>0 && nearWeight<1)
            road=lerp(road,SAMPLE_TEXTURE2D_GRAD(_SurvivalRoadMiddle,sampler_SurvivalRoadNear,midUV,midDX,midDY).r*.88,midWeight);
        if(nearWeight>0)
            road=lerp(road,SAMPLE_TEXTURE2D_GRAD(_SurvivalRoadNear,sampler_SurvivalRoadNear,nearUV,nearDX,nearDY).r*.88,nearWeight);
    }
    albedo=lerp(albedo,float3(.17,.17,.16),mask.r*.45*(1-coverage));
    albedo=lerp(albedo,float3(.105,.11,.115),road);
    roughness=lerp(roughness,.84,road);
    float night = 1-smoothstep(-.12,.12,dot(direction,_SurvivalInfrastructureLight.xyz));
    return float3(1,.65,.31)*mask.b*night*_SurvivalInfrastructureLight.w;
}
#endif
