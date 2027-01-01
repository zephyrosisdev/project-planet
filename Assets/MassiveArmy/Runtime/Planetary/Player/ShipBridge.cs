using System;
using System.Collections.Generic;
using MassiveArmy.Industrial;
using UnityEngine;
namespace MassiveArmy.Planetary {
    /// <summary>Curved bridge window in cockpit space, shared by the offline ship, server contacts and
    /// the glazing. ArtSource/ModularShip/Hull/build_interior.py frames the same outline.</summary>
    internal static class ShipBridge {
        static readonly Vector2[] Outline={new Vector2(-9,-3),new Vector2(-9,.2f),new Vector2(-9,3.2f),new Vector2(-7.6f,5.5f),new Vector2(-5.4f,7.15f),new Vector2(-2.8f,8.05f),new Vector2(0,8.35f),new Vector2(2.8f,8.05f),new Vector2(5.4f,7.15f),new Vector2(7.6f,5.5f),new Vector2(9,3.2f),new Vector2(9,.2f),new Vector2(9,-3)};
        // Height and lean of the glass at sill, bulge and header. The lean is radial about the bridge centre.
        static readonly Vector2[] Profile={new Vector2(-2.45f,-.35f),new Vector2(.2f,0),new Vector2(2.75f,-.8f)};
        internal static int Segments=>Outline.Length-1;
        // Right-hand wall of each room in module space (x, z), aft to fore; the left side mirrors it.
        static readonly Dictionary<string,Vector2[]> Plans=new Dictionary<string,Vector2[]>{
            {"corridor",new[]{new Vector2(9,-6),new Vector2(9,-5),new Vector2(6,-2.5f),new Vector2(6,2.5f),new Vector2(9,5),new Vector2(9,6)}},
            {"engineering",new[]{new Vector2(3.7f,-6),new Vector2(5.5f,-3.8f),new Vector2(5.5f,3.8f),new Vector2(3.7f,6)}},
            {"cockpit",new[]{new Vector2(6.5f,-8),new Vector2(9,-5),new Vector2(9,-3)}},
            {"hangar",new[]{new Vector2(18,-24),new Vector2(25.5f,-16.5f),new Vector2(25.5f,16.5f),new Vector2(18,24)}}};
        /// <summary>Whether a module-space spot is on the room side of the shaped walls and window.
        /// Behind them the old deck is still solid, so clearance alone does not rule it out.</summary>
        internal static bool Inside(string module,float x,float z,bool glazed){
            if(!Plans.TryGetValue(module,out var plan))return true;
            x=Mathf.Abs(x);
            float half=Along(plan,z<plan[0].y?plan[0].y:z,true);
            if(module=="cockpit"&&z>plan[plan.Length-1].y)return glazed?x<9&&(z<3.2f||z<Along(Outline,-x,false)+Profile[0].y):x<9;
            if(module=="engineering"&&Mathf.Abs(z)>5.7f)half=Mathf.Min(half,3.7f);
            return x<half;
        }
        // Walls read x from z; the window outline reads z from x.
        static float Along(Vector2[] line,float at,bool wall){
            for(int i=0;i<line.Length-1;i++){
                float a=wall?line[i].y:line[i].x,b=wall?line[i+1].y:line[i+1].x;
                if(at>=a&&at<=b)return Mathf.Lerp(wall?line[i].x:line[i].y,wall?line[i+1].x:line[i+1].y,(at-a)/(b-a));
            }
            return wall?line[line.Length-1].x:line[0].y;
        }
        /// <summary>Boxes whose inner faces follow the shaped walls. Straight runs already have solids.</summary>
        internal static void Walls(string module,Action<FramePose,Vector3> box){
            if(!Plans.TryGetValue(module,out var plan))return;
            float height=module=="hangar"?10:6;
            // Flat returns where a narrowed room end meets a wider opening.
            foreach(int side in new[]{-1,1}){
                if(module=="cockpit")box(ShipModules.P(7.75f*side,0,-7.85f),new Vector3(2.5f,height,.3f));
                if(module=="engineering")foreach(int end in new[]{-1,1})box(ShipModules.P(4.6f*side,0,5.85f*end),new Vector3(1.8f,height,.3f));
            }
            for(int i=0;i<plan.Length-1;i++){
                if(Mathf.Approximately(plan[i].x,plan[i+1].x)&&plan[i].x==(module=="hangar"?25.5f:module=="engineering"?5.5f:9))continue;
                for(int side=-1;side<=1;side+=2){
                    Vector2 a=new Vector2(plan[side>0?i:i+1].x*side,plan[side>0?i:i+1].y),b=new Vector2(plan[side>0?i+1:i].x*side,plan[side>0?i+1:i].y);
                    Vector2 along=b-a,outward=new Vector2(along.y,-along.x).normalized,middle=(a+b)*.5f+outward*.2f;
                    box(ShipModules.P(middle.x,0,middle.y,Mathf.Atan2(-along.y,along.x)*Mathf.Rad2Deg),new Vector3(along.magnitude+.1f,height,.4f));
                }
            }
        }
        internal static void Collision(int i,out FramePose centre,out Vector3 size){
            Vector2 a=Outline[i],b=Outline[i+1],middle=(a+b)*.5f,along=b-a;
            middle+=Outward(middle)*Profile[0].y;
            centre=ShipModules.P(middle.x,0,middle.y,Mathf.Atan2(-along.y,along.x)*Mathf.Rad2Deg);
            size=new Vector3(along.magnitude+.15f,6,.4f);
        }
        static Vector2 Outward(Vector2 point)=>(point-new Vector2(0,-1)).normalized;
        static Vector3 Glass(int point,int ring){var at=Outline[point]+Outward(Outline[point])*Profile[ring].y;return new Vector3(at.x,Profile[ring].x,at.y);}
        /// <summary>Both faces, so the window reads from the seat and from outside.</summary>
        internal static void Glazing(ModularGeometry geometry,Func<Vector3,Vector3> place,Color colour){
            for(int i=0;i<Segments;i++)for(int ring=0;ring<Profile.Length-1;ring++){
                Vector3 a=place(Glass(i,ring)),b=place(Glass(i+1,ring)),c=place(Glass(i+1,ring+1)),d=place(Glass(i,ring+1));
                geometry.Quad(a,b,c,d,colour);geometry.Quad(d,c,b,a,colour);
            }
        }
    }
}
