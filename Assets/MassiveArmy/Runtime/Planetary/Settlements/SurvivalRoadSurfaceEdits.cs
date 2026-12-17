using System;
using UnityEngine;

namespace MassiveArmy.Planetary
{
    public sealed partial class PlanetTerrainEdits
    {
        // Snapshot the bounded edit records for the requested mesh. Neither crater/plateau editing
        // nor disposal of a GPU constant buffer can change a worker's view part way through a road.
        internal Func<Double3,float,float> CaptureHeightModifier()
        {
            if(Count==0&&plateauCount==0)return null;
            var crater=new Vector4[Count];
            var shape=new Vector4[Count];
            var plateau=new Vector4[plateauCount];
            Array.Copy(craters,crater,crater.Length);Array.Copy(profiles,shape,shape.Length);
            Array.Copy(plateaus,plateau,plateau.Length);
            float radius=definition.radius;bool precise=PreciseEdits;
            float Distance(Double3 direction,Vector4 feature)
            {
                var centre=new Vector3(feature.x,feature.y,feature.z);
                if(!precise)return (direction.Float.normalized-centre).magnitude*radius;
                var c=new Double3(centre);
                return (float)((direction-c*(1/c.Magnitude)).Magnitude*radius);
            }
            return (direction,height)=>{
                foreach(var pad in plateau){
                    float blend=Mathf.SmoothStep(0,1,Mathf.InverseLerp(260,540,Distance(direction,pad)));
                    height=Mathf.Lerp(pad.w,height,blend);
                }
                float low=0,high=0;
                for(int i=0;i<crater.Length;i++){
                    float delta=Profile(Distance(direction,crater[i])/crater[i].w,shape[i].x);
                    low=Mathf.Min(low,delta);high=Mathf.Max(high,delta);
                }
                return height+low+high;
            };
        }
    }
}
