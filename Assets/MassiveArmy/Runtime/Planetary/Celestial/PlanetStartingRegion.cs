using System;
using System.Linq;
using UnityEngine;
namespace MassiveArmy.Planetary
{
    /// <summary>One bounded startup search for a naturally connected mainland, before any base pads are applied.</summary>
    public static class PlanetStartingRegion
    {
        public static float CoastDistance(PlanetDefinition definition,Vector3 point){
            var east=Vector3.Cross(Mathf.Abs(point.y)>.95f?Vector3.right:Vector3.up,point).normalized;var north=Vector3.Cross(point,east);
            foreach(float distance in new[]{3000f,6000f,12000f})for(int i=0;i<12;i++){float a=i*Mathf.PI/6;var d=(point+(east*Mathf.Cos(a)+north*Mathf.Sin(a))*(distance/definition.radius)).normalized;if(PlanetTerrainEdits.BaseHeight(definition,d)<definition.oceanHeight)return distance;}
            return 24000;
        }
        public static Vector3 SelectCoastal(PlanetDefinition definition,Vector3 preferred){
            Vector3 best=Vector3.zero;float score=float.MaxValue;
            foreach(var d in Candidates(definition,preferred))if(ExpansionPlain(definition,d)){float coast=CoastDistance(definition,d);if(coast<score){score=coast;best=d;}if(coast<=6000)return d;}
            return best.sqrMagnitude>.5f?best:Select(definition,preferred);
        }
        public static Vector3 Select(PlanetDefinition definition,Vector3 preferred){
            bool seekMountains=!definition.AirlessTerrain&&definition.terrainGeneration>=PlanetDefinition.FirstPlateTerrainVersion&&definition.stampTerrain&&definition.radius>=20000;
            if(seekMountains&&definition.terrainGeneration>=PlanetDefinition.FoothillStartTerrainVersion&&
               TryVisibleStart(definition,preferred,out var foothill,out _))return foothill;
            Vector3 fallback=Vector3.zero;
            foreach(var d in Candidates(definition,preferred)){
                if(!ConnectedPlain(definition,d))continue;
                if(!seekMountains||HasNearbyMountains(definition,d))return d;
                if(fallback==Vector3.zero)fallback=d;
            }
            if(fallback!=Vector3.zero)return fallback;
            throw new InvalidOperationException("No connected dry starting region found; refusing to raise isolated ocean islands.");
        }
        public static bool TryVisibleStart(PlanetDefinition definition,Vector3 preferred,out Vector3 start,out Vector3 summit){
            start=summit=default;
            if(!definition.stampTerrain||definition.radius<20000||definition.terrainHeight<=0)return false;
            var sites=PlanetStampLibrary.Shared.AuthoredStampSites(definition)
                .OrderByDescending(site=>site.slice>=14)
                .ThenByDescending(site=>Vector3.Dot(site.centre,preferred));
            float radius=definition.radius;
            foreach(var site in sites){
                Vector3 peak=site.centre;
                float peakHeight=PlanetTerrainEdits.BaseHeight(definition,peak);
                for(int x=-2;x<=2;x++)for(int y=-2;y<=2;y++){
                    var sample=(site.centre+(site.right*x+site.up*y)*.13f).normalized;
                    float h=PlanetTerrainEdits.BaseHeight(definition,sample);
                    if(h>peakHeight){peak=sample;peakHeight=h;}
                }
                if(peakHeight<definition.oceanHeight+300)continue;
                var east=Vector3.Cross(Mathf.Abs(peak.y)>.95f?Vector3.right:Vector3.up,peak).normalized;
                var north=Vector3.Cross(peak,east);
                float maxDistance=Mathf.Min(85000,Mathf.Max(12000,radius*.19f));
                for(float distance=6500;distance<=maxDistance;distance*=1.36f)
                for(int i=0;i<12;i++){
                    float angle=i*Mathf.PI/6;
                    var candidate=(peak+(east*Mathf.Cos(angle)+north*Mathf.Sin(angle))*(distance/radius)).normalized;
                    float ground=PlanetTerrainEdits.BaseHeight(definition,candidate);
                    float rise=peakHeight-ground;
                    if(rise<SummitRise(definition,distance)||ground<definition.oceanHeight+60||!ConnectedPlain(definition,candidate))continue;
                    if(!ClearSummitView(definition,candidate,ground,peak,peakHeight))continue;
                    start=candidate;
                    summit=peak;
                    return true;
                }
            }
            return false;
        }
        internal static bool VisibleSummit(PlanetDefinition definition,Vector3 position,Vector3 summit){
            float ground=PlanetTerrainEdits.BaseHeight(definition,position);
            float peak=PlanetTerrainEdits.BaseHeight(definition,summit);
            float distance=CubeSphere.ArcDistance(position,summit,definition.radius);
            return peak-ground>=SummitRise(definition,distance)&&ClearSummitView(definition,position,ground,summit,peak);
        }
        static float SummitRise(PlanetDefinition definition,float distance){
            float minimum=definition.terrainGeneration>=PlanetDefinition.WiderStampTerrainVersion
                ?Mathf.Max(280,definition.terrainHeight*(definition.terrainGeneration>=PlanetDefinition.TallStampTerrainVersion?1.9f:1.7f))
                :definition.terrainGeneration>=PlanetDefinition.StampOnlyTerrainVersion?Mathf.Max(280,definition.terrainHeight*1.2f):280;
            return Mathf.Max(minimum,distance*.014f);
        }
        static bool ClearSummitView(PlanetDefinition definition,Vector3 position,float ground,Vector3 summit,float peak){
            double radius=definition.radius;
            var eye=new Double3(position)*(radius+ground+3);
            var top=new Double3(summit)*(radius+peak);
            for(int sample=1;sample<12;sample++){
                var ray=eye+(top-eye)*(sample/12.0);
                if(ray.Magnitude<=radius+PlanetTerrainEdits.BaseHeight(definition,PlanetPrecisionPolicy.Direction(ray)))return false;
            }
            return true;
        }
        static bool HasNearbyMountains(PlanetDefinition definition,Vector3 point){
            var east=Vector3.Cross(Mathf.Abs(point.y)>.95f?Vector3.right:Vector3.up,point).normalized;
            var north=Vector3.Cross(point,east);
            float maxStep=definition.terrainGeneration>=PlanetDefinition.ProceduralRangeTerrainVersion?180000:12000;
            float step=Mathf.Clamp(definition.radius*.055f,3500,maxStep)/definition.radius;
            float minimumRise=Mathf.Abs(definition.terrainHeight)*.085f;
            float homeHeight=PlanetTerrainEdits.BaseHeight(definition,point);
            for(int ring=1;ring<=3;ring++)for(int i=0;i<16;i++){
                float angle=i*Mathf.PI/8;
                var direction=(point+(east*Mathf.Cos(angle)+north*Mathf.Sin(angle))*(ring*step)).normalized;
                float h=PlanetTerrainEdits.BaseHeight(definition,direction);
                if(h<=definition.oceanHeight+minimumRise)continue;
                if(PlanetTerrainEdits.MountainWeight(definition,direction)>.46f||
                   (definition.radius>PlanetDefinition.TargetRadius&&h-homeHeight>minimumRise))return true;
            }
            return false;
        }
        internal static System.Collections.Generic.IEnumerable<Vector3> Candidates(PlanetDefinition definition,Vector3 preferred){
            preferred.Normalize();var east=Vector3.Cross(Mathf.Abs(preferred.y)>.9999f?Vector3.forward:Vector3.up,preferred).normalized;var north=Vector3.Cross(preferred,east);
            for(int i=0;i<256;i++){float a=i*2.39996323f,r=Mathf.Sqrt(i)*1800;yield return (preferred+(east*Mathf.Cos(a)+north*Mathf.Sin(a))*(r/definition.radius)).normalized;}
            for(int i=0;i<1024;i++){float y=1-2*(i+.5f)/1024,a=i*2.39996323f,r=Mathf.Sqrt(1-y*y);yield return new Vector3(r*Mathf.Cos(a),y,r*Mathf.Sin(a));}
        }
        // Search a deterministic 30-degree cap around the antipode. Never manufacture an ocean island.
        internal static System.Collections.Generic.IEnumerable<Vector3> OppositeCandidates(PlanetDefinition definition,Vector3 home){
            var opposite=-home.normalized;var east=Vector3.Cross(Mathf.Abs(opposite.y)>.95f?Vector3.right:Vector3.up,opposite).normalized;var north=Vector3.Cross(opposite,east);
            for(int i=0;i<2048;i++){float angle=i*2.39996323f,r=Mathf.Sqrt(i/2047f)*Mathf.Tan(30*Mathf.Deg2Rad);yield return (opposite+(east*Mathf.Cos(angle)+north*Mathf.Sin(angle))*r).normalized;}
        }
        // Regional towns need a usable local site and a dry corridor, not the
        // perfectly uniform 3.6 km square required by the initial base fixture.
        internal static bool RegionalSite(PlanetDefinition definition,Vector3 home,Vector3 parent){
            var east=Vector3.Cross(Mathf.Abs(home.y)>.95f?Vector3.right:Vector3.up,home).normalized;var north=Vector3.Cross(home,east);float low=float.MaxValue,high=float.MinValue;
            for(int x=-1;x<=1;x++)for(int z=-1;z<=1;z++){var d=(home+(east*x+north*z)*(300/definition.radius)).normalized;float h=PlanetTerrainEdits.BaseHeight(definition,d);if(h<definition.oceanHeight+2)return false;low=Mathf.Min(low,h);high=Mathf.Max(high,h);if(high-low>160)return false;}
            for(int i=1;i<16;i++)if(PlanetTerrainEdits.BaseHeight(definition,Vector3.Slerp(parent,home,i/16f))<definition.oceanHeight+.2f)return false;return true;
        }
        internal static bool ExpansionPlain(PlanetDefinition definition,Vector3 home){
            var east=Vector3.Cross(Mathf.Abs(home.y)>.95f?Vector3.right:Vector3.up,home).normalized;var north=Vector3.Cross(home,east);float low=float.MaxValue,high=float.MinValue;
            for(int x=-1800;x<=1800;x+=450)for(int z=-1800;z<=1800;z+=450){var d=(home+(east*x+north*z)/definition.radius).normalized;
                if(PlanetTerrainEdits.MountainWeight(definition,d)>.1f)return false;float h=PlanetTerrainEdits.BaseHeight(definition,d);if(h<definition.oceanHeight+60)return false;
                low=Mathf.Min(low,h);high=Mathf.Max(high,h);if(high-low>300)return false;
            }return true;
        }
        public static bool ConnectedPlain(PlanetDefinition definition,Vector3 home){
            var east=Vector3.Cross(Mathf.Abs(home.y)>.9999f?Vector3.forward:Vector3.up,home).normalized;var north=Vector3.Cross(home,east);float low=float.MaxValue,high=float.MinValue;
            bool checkLocalRelief=definition.terrainGeneration>=PlanetDefinition.FoothillStartTerrainVersion;
            // Both 4.5 km-separated homes, expansion areas and a 4 km-wide land corridor must already be dry plains.
            for(int x=-2000;x<=6500;x+=500)for(int z=-2000;z<=2000;z+=500){var d=(home+(east*x+north*z)/definition.radius).normalized;
                if(!checkLocalRelief&&PlanetTerrainEdits.MountainWeight(definition,d)>.1f)return false;float h=PlanetTerrainEdits.BaseHeight(definition,d);
                if(h<definition.oceanHeight+60)return false;low=Mathf.Min(low,h);high=Mathf.Max(high,h);if(high-low>(checkLocalRelief?95:300))return false;
            }return true;
        }
    }
}
