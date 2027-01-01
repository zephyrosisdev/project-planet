using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
namespace MassiveArmy.Planetary
{
    // Reuse the original authored sun/volume when launched from the main menu.
    public sealed class PlanetLighting : IDisposable
    {
        public Light Sun {get;}
        public Volume Atmosphere {get;}
        readonly BattleVisualSettings settings;
        readonly Quaternion savedRotation;readonly LightShadows savedShadows;readonly Color savedColour;
        readonly Light savedSun;
        readonly HDAdditionalLightData sunData;
        readonly float savedDimmer;
        readonly bool borrowed;
        readonly GameObject owned;
        readonly VolumeProfile profile;
        int lightingHash;
        // Shared with the main menu's "Realtime shadows" toggle.
        const string ShadowPreference="Army.Shadows";
        static bool shadowsEnabled=true;
        public static bool ShadowsEnabled{get=>shadowsEnabled;set{shadowsEnabled=value;PlayerPrefs.SetInt(ShadowPreference,value?1:0);PlayerPrefs.Save();}}
        readonly HDAdditionalCameraData cameraData;
        readonly GameObject shadowObject;
        readonly VolumeProfile shadowProfile;
        GameObject companionObject;Light companion;
        Light nightLight;
        /// <summary>0 in daylight, 1 on the dark side near the ground.</summary>
        internal static float Night;
        HDAdditionalLightData nightData;
        bool usingNightShadows;
        /// <summary>How much starlight reaches the ship: none in the middle of a wormhole, where one star gives way to another.</summary>
        internal float Starlight=1;
        internal void SetCompanion(Vector3 direction,Color colour,float relativePower){
            if(companion==null&&relativePower<=.001f)return;
            if(companion==null){companionObject=new GameObject("Binary companion starlight");companionObject.transform.SetParent(Sun.transform.parent,false);companion=companionObject.AddComponent<Light>();companion.type=LightType.Directional;companion.shadows=LightShadows.None;companionObject.AddComponent<HDAdditionalLightData>();}
            companion.enabled=relativePower>.001f;companion.transform.rotation=Quaternion.LookRotation(-direction,Vector3.up);companion.color=Color.Lerp(Color.white,colour,.25f);
            companion.GetComponent<HDAdditionalLightData>().SetIntensity(Mathf.Max(0,Sun.intensity*relativePower*Starlight),LightUnit.Lux);
        }
        public PlanetLighting(Camera camera,Transform parent,Vector3 home)
        {
            settings=Resources.Load<BattleVisualSettings>("MassiveArmy/BattleVisualSettings");savedSun=RenderSettings.sun;
            var authored=UnityEngine.Object.FindAnyObjectByType<BattleLightingRig>();
            var hd=camera.GetComponent<HDAdditionalCameraData>();if(hd==null)hd=camera.gameObject.AddComponent<HDAdditionalCameraData>();
            hd.customRenderingSettings=true;hd.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.CustomPass]=true;hd.renderingPathCustomFrameSettings.SetEnabled(FrameSettingsField.CustomPass,true);
            hd.stopNaNs=true;
            hd.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.StopNaN]=true;
            hd.renderingPathCustomFrameSettings.SetEnabled(FrameSettingsField.StopNaN,true);
            hd.clearColorMode=HDAdditionalCameraData.ClearColorMode.Color;hd.backgroundColorHDR=new Color(.004f,.007f,.015f);
            if(authored!=null&&authored.sun!=null&&authored.atmosphere!=null){
                borrowed=true;Sun=authored.sun;Atmosphere=authored.atmosphere;savedRotation=Sun.transform.rotation;savedShadows=Sun.shadows;savedColour=Sun.color;
                Sun.transform.rotation=Quaternion.FromToRotation(Vector3.up,home)*savedRotation;authored.Configure(camera,true);
            }else{
                owned=new GameObject("Planet sun and atmosphere");owned.transform.SetParent(parent,false);
                Sun=owned.AddComponent<Light>();Sun.type=LightType.Directional;
                Sun.transform.rotation=Quaternion.FromToRotation(Vector3.up,home)*Quaternion.Euler(60,-35,0);
                Sun.gameObject.AddComponent<HDAdditionalLightData>();
                Atmosphere=owned.AddComponent<Volume>();Atmosphere.isGlobal=true;Atmosphere.priority=100;
                profile=ScriptableObject.CreateInstance<VolumeProfile>();Atmosphere.sharedProfile=profile;
                settings.ApplyLighting(profile,Sun);lightingHash=settings.LightingHash;
                var shadows=profile.Add<HDShadowSettings>();shadows.maxShadowDistance.Override(2600);
                shadows.cascadeShadowSplit0.Override(.45f);shadows.cascadeShadowSplit1.Override(.62f);shadows.cascadeShadowSplit2.Override(.8f);
                var hdLight=Sun.GetComponent<HDAdditionalLightData>();hdLight.SetShadowResolution(2048);hdLight.normalBias=.1f;
                var rig=owned.AddComponent<BattleLightingRig>();rig.sun=Sun;rig.atmosphere=Atmosphere;rig.Configure(camera,true);
            }
            sunData=Sun.GetComponent<HDAdditionalLightData>();
            // Spend the shadow atlas near the player. A multi-kilometre range blurs buildings
            // into faint smudges and loses trees and fences altogether.
            shadowsEnabled=PlayerPrefs.GetInt(ShadowPreference,1)!=0;
            cameraData=hd;
            shadowObject=new GameObject("Planet shadow range");shadowObject.transform.SetParent(parent,false);
            var range=shadowObject.AddComponent<Volume>();range.isGlobal=true;range.priority=200;
            shadowProfile=ScriptableObject.CreateInstance<VolumeProfile>();range.sharedProfile=shadowProfile;
            var cascades=shadowProfile.Add<HDShadowSettings>();cascades.maxShadowDistance.Override(400);cascades.cascadeShadowSplitCount.Override(4);
            cascades.cascadeShadowSplit0.Override(.05f);cascades.cascadeShadowSplit1.Override(.15f);cascades.cascadeShadowSplit2.Override(.4f);
            savedDimmer=sunData!=null?sunData.lightDimmer:1;
            Update();
        }
        public void Update(){
            if(!borrowed&&settings.LightingHash!=lightingHash){settings.ApplyLighting(profile,Sun);lightingHash=settings.LightingHash;}
            var current=Atmosphere.HasInstantiatedProfile()?Atmosphere.profile:Atmosphere.sharedProfile;
            settings.ApplyArmyLighting(Sun,current);
        }
        public void UpdateGroundNight(Vector3 up,double altitude)
        {
            float elevation=Vector3.Dot(up,-Sun.transform.forward);
            cameraData.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.ShadowMaps]=true;
            cameraData.renderingPathCustomFrameSettings.SetEnabled(FrameSettingsField.ShadowMaps,shadowsEnabled);
            // Skylight for surfaces facing away from the sun or standing in shadow. It fades
            // out through dusk and with altitude, leaving night and orbital views unchanged.
            float skylight=Sun.enabled?Sun.intensity*.17f*Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.08f,.25f,elevation))*
                (1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(4500,18000,(float)altitude))):0;
            Shader.SetGlobalVector("_PlanetSkyAmbient",new Vector4(.7f,.82f,1,0)*skylight);
            Shader.SetGlobalVector("_PlanetSkyUp",up);
            float night=(1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.19f,-.025f,elevation)))*
                (1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(4500,18000,(float)altitude)));
            Night=night;
            if(sunData!=null)sunData.lightDimmer=savedDimmer*(1-night)*Starlight;
            if(nightLight==null&&night>.001f)
            {
                var lightObject=new GameObject("Night sky illumination");
                lightObject.transform.SetParent(Sun.transform.parent,false);
                nightLight=lightObject.AddComponent<Light>();
                nightLight.type=LightType.Directional;
                nightLight.color=new Color(.47f,.64f,1);
                nightData=lightObject.AddComponent<HDAdditionalLightData>();
                nightData.SetShadowResolution(1024);
                nightData.normalBias=.13f;
                nightData.shadowDimmer=.72f;
                nightData.SetIntensity(Mathf.Clamp(settings.sunLux*.018f,0,900),LightUnit.Lux);
            }
            if(nightLight==null)return;
            nightLight.enabled=night>.001f;
            bool nightShadows=night>.5f;
            nightLight.shadows=nightShadows?LightShadows.Soft:LightShadows.None;
            if(nightLight.enabled)
            {
                var direction=(Sun.transform.forward*.72f+up*.55f).normalized;
                nightLight.transform.rotation=Quaternion.FromToRotation(Vector3.forward,-direction);
                nightData.lightDimmer=night;
            }
            if(nightShadows)Sun.shadows=LightShadows.None;
            else if(usingNightShadows)Sun.shadows=LightShadows.Soft;
            usingNightShadows=nightShadows;
        }
        public void Dispose(){
            Night=0;Shader.SetGlobalVector("_PlanetSkyAmbient",Vector4.zero);
            ArmyLifetime.Destroy(shadowObject);ArmyLifetime.Destroy(shadowProfile);
            if(sunData!=null)sunData.lightDimmer=savedDimmer;
            if(nightLight!=null)ArmyLifetime.Destroy(nightLight.gameObject);
            if(borrowed&&Sun!=null){Sun.transform.rotation=savedRotation;Sun.shadows=savedShadows;Sun.color=savedColour;settings.ApplyArmyLighting(Sun,Atmosphere.HasInstantiatedProfile()?Atmosphere.profile:Atmosphere.sharedProfile);}
            RenderSettings.sun=savedSun;ArmyLifetime.Destroy(companionObject);ArmyLifetime.Destroy(owned);ArmyLifetime.Destroy(profile);
        }
    }
}
