using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace MassiveArmy.Planetary
{
    // Switchable floodlights, running lights and the cabin's night mode. Presentation only.
    public sealed partial class PlanetSpacecraft
    {
        public bool ExternalLights;
        readonly List<Light> floodlights=new List<Light>();
        readonly Dictionary<Light,float> cabinBase=new Dictionary<Light,float>();
        readonly Dictionary<Material,Color> glowBase=new Dictionary<Material,Color>();
        GameObject exteriorLightRoot;long exteriorLightRevision=-1;float shownNight=-1;int shownCabinLights=-1;
        Material lensMaterial,portMaterial,starboardMaterial;

        /// <summary>A fitting whose emissive paint fades with the cabin's night mode.</summary>
        void NightGlow(Material material){glowBase[material]=material.GetColor("_EmissiveColor");shownNight=-1;}

        void PresentShipLighting(){
            if(assembly==null||!assembly.Grid||hull==null)return;
            if(exteriorLightRoot==null||exteriorLightRevision!=assembly.revision)BuildExteriorLights();
            if(exteriorLightRoot==null)return;
            foreach(var light in floodlights)if(light!=null&&light.enabled!=ExternalLights){light.enabled=ExternalLights;shownNight=-1;}
            float night=PlanetLighting.Night;
            if(Mathf.Abs(night-shownNight)<.01f&&shownCabinLights==cabinLights.Count)return;
            shownNight=night;shownCabinLights=cabinLights.Count;
            float lamps=Mathf.Lerp(1,.34f,night),glow=Mathf.Lerp(1,.22f,night);
            foreach(var light in cabinLights){
                if(light==null)continue;
                if(!cabinBase.TryGetValue(light,out var full))cabinBase.Add(light,full=light.intensity);
                light.intensity=full*lamps;
            }
            foreach(var pair in glowBase)if(pair.Key!=null){pair.Key.SetColor("_EmissiveColor",pair.Value*glow);HDMaterial.ValidateMaterial(pair.Key);}
            if(hullMaterial!=null)hullMaterial.SetFloat("_Night",night);
            if(lensMaterial!=null){lensMaterial.SetColor("_EmissiveColor",new Color(1,.93f,.8f)*(ExternalLights?9000:0));HDMaterial.ValidateMaterial(lensMaterial);}
        }

        void BuildExteriorLights(){
            DisposeExteriorLights();
            exteriorLightRevision=assembly.revision;
            exteriorLightRoot=new GameObject("Ship external lights");exteriorLightRoot.transform.SetParent(hull.transform,false);
            var b=GridBounds();if(b.size.sqrMagnitude<1)return;
            float x=b.extents.x,midY=b.center.y,front=b.max.z,back=b.min.z,bottom=b.min.y;
            lensMaterial=Lens("Floodlight lens",Color.white*.5f,Color.black);
            portMaterial=Lens("Port running light",new Color(.5f,.02f,.02f),new Color(1,.04f,.02f)*900);
            starboardMaterial=Lens("Starboard running light",new Color(.02f,.45f,.1f),new Color(.04f,1,.2f)*900);
            // A roof-mounted long beam reaches past the nose, which hides the near ground from the seat.
            Flood(new Vector3(0,b.max.y+.4f,front-5),new Vector3(0,-.09f,1),160000000,34,600);
            // Two landing beams off the bow, a flood each side, one under the belly and one over the ramp.
            foreach(int side in new[]{-1,1}){
                Flood(new Vector3(side*2.2f,bottom+1.2f,front+.3f),new Vector3(side*.12f,-.2f,1),7000000,72,300);
                Flood(new Vector3(side*(x+.3f),midY,b.center.z),new Vector3(side,-.55f,.1f),1400000,120,100);
                Lamp(side<0?portMaterial:starboardMaterial,new Vector3(side*(x+.05f),midY,b.center.z),.16f);
            }
            Flood(new Vector3(0,bottom-.2f,b.center.z),Vector3.down,350000,150,40);
            Flood(new Vector3(0,midY+1.2f,back-.3f),new Vector3(0,-.6f,-1),1500000,105,110);
            shownNight=-1;
        }
        Material Lens(string name,Color colour,Color emissive){
            var material=new Material(steel){name=name};material.SetColor("_BaseColor",colour);material.SetColor("_EmissiveColor",emissive);
            HDMaterial.ValidateMaterial(material);return material;
        }
        void Lamp(Material material,Vector3 at,float size){
            var lamp=GameObject.CreatePrimitive(PrimitiveType.Sphere);lamp.name="Ship lamp";UnityEngine.Object.DestroyImmediate(lamp.GetComponent<Collider>());
            lamp.transform.SetParent(exteriorLightRoot.transform,false);lamp.transform.localPosition=at;lamp.transform.localScale=Vector3.one*size;
            var renderer=lamp.GetComponent<MeshRenderer>();renderer.sharedMaterial=material;renderer.shadowCastingMode=ShadowCastingMode.Off;
        }
        void Flood(Vector3 at,Vector3 direction,float candela,float angle,float range){
            var go=new GameObject("Ship floodlight");go.transform.SetParent(exteriorLightRoot.transform,false);
            go.transform.localPosition=at;go.transform.localRotation=Quaternion.LookRotation(direction.normalized,Mathf.Abs(direction.normalized.y)>.95f?Vector3.forward:Vector3.up);
            var light=go.AddComponent<Light>();light.type=LightType.Spot;go.AddComponent<HDAdditionalLightData>();
            light.spotAngle=angle;light.innerSpotAngle=angle*.6f;light.color=new Color(1,.93f,.82f);
            light.lightUnit=LightUnit.Candela;light.intensity=candela;light.range=range;light.shadows=LightShadows.None;light.enabled=ExternalLights;
            floodlights.Add(light);Lamp(lensMaterial,at,.28f);
        }
        void DisposeExteriorLights(){
            floodlights.Clear();ArmyLifetime.Destroy(exteriorLightRoot);exteriorLightRoot=null;
            ArmyLifetime.Destroy(lensMaterial);ArmyLifetime.Destroy(portMaterial);ArmyLifetime.Destroy(starboardMaterial);
        }
    }
}
