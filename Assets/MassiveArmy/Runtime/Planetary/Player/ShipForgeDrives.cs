using UnityEngine;
using static MassiveArmy.Planetary.ForgeMesh;
namespace MassiveArmy.Planetary {
    /// <summary>Drive families. Every fitting has a job: propellant runs from the ship end through a pump
    /// to the chamber, coolant runs down the bell and back, and bolts sit on the joints they hold.</summary>
    internal static class ShipForgeDrives {
        static readonly Quaternion Ahead=Quaternion.identity,Astern=Quaternion.Euler(0,180,0);
        internal static void Make(ForgeMesh m,DriveRecipe recipe){
            switch(recipe.part){
                case "engine":Rocket(m,recipe,Vector3.zero,1.5f,4.5f);break;
                case "engine-heavy":Rocket(m,recipe,new Vector3(1.5f,1.5f,0),3,7.5f);break;
                case "ion":Ion(m,recipe);break;
                case "fusion":Fusion(m,recipe,new Vector3(1.5f,1.5f,0));break;
                case "fold-core":case FoldFrame:FoldCage(m,recipe);break;
                case "coil":Coil(m,recipe,false);break;
                case "coil-corner":Coil(m,recipe,true);break;
                default:throw new System.ArgumentException("No drive recipe for "+recipe.part);
            }
        }
        /// <summary>Where a drive's exhaust leaves it: mouth centre in part space, and its radius in w.</summary>
        internal static Vector4[] Mouths(string part,int chambers){
            if(part=="ion"){
                float r=chambers==1?1.02f:chambers==4?.5f:.36f,lip=-.70f-.34f*Mathf.Lerp(1,1.5f,r);var grids=new Vector4[chambers];
                for(int i=0;i<chambers;i++){float a=chambers==4?Mathf.PI*.25f+i*Mathf.PI*.5f:i*Mathf.PI/3;Vector3 at=chambers==1||chambers==7&&i==6?Vector3.zero:Polar(Vector3.zero,a,chambers==4?.86f:.84f,0);grids[i]=new Vector4(at.x,at.y,lip,r*.93f);}
                return grids;
            }
            if(part=="fusion")return new[]{new Vector4(1.5f,1.5f,-1.12f,2.4f)};
            float half=part=="engine-heavy"?3:1.5f,centre=part=="engine-heavy"?1.5f:0;var bells=Bells(chambers,half);var mouths=new Vector4[bells.Length];
            for(int i=0;i<bells.Length;i++)mouths[i]=new Vector4(centre+bells[i].x,centre+bells[i].y,-1.4f,bells[i].z*.96f);
            return mouths;
        }
        static Vector3 Polar(Vector3 c,float angle,float radius,float z)=>c+new Vector3(Mathf.Cos(angle)*radius,Mathf.Sin(angle)*radius,z);
        /// <summary>The painted collar that joins a drive to the ship, open at the back round its machinery.</summary>
        static void Collar(ForgeMesh m,Vector3 c,float half,float front,float back){
            float r=half*.24f,k=half/1.5f;
            m.Casing(c,Paint,new Section(back,half*.93f,r),new Section(back+.14f*k,half*.955f,r),new Section(front-.16f*k,half*.955f,r),new Section(front,half*.93f,r));
            m.Casing(c,Armour,new Section(back,half*.8f,r,.5f),new Section(back,half*.93f,r));
            m.Casing(c,Armour,new Section(back+.3f*k,half*.8f,r,.3f),new Section(back,half*.8f,r,.6f));
            m.Plate(c,Armour,new Section(back+.3f*k,half*.8f,r,.45f),-1);
            m.Plate(c,Armour,new Section(front,half*.93f,r),1);
            float band=back+(front-back)*.3f;
            m.Casing(c,Paint2,new Section(band,half*.955f,r),new Section(band,half*.968f,r),new Section(band+.13f*k,half*.968f,r),new Section(band+.13f*k,half*.955f,r));
            if(!m.Close)return;
            for(int side=0;side<4;side++){
                var q=Quaternion.Euler(0,0,90*side);
                m.BoltRow(c+q*new Vector3(half*.86f,-half*.6f,back),c+q*new Vector3(half*.86f,half*.6f,back),Vector3.back,7,.075f*k);
                // Access panel, latches and a lifting eye on each cheek.
                float mid=(band+.13f*k+front)*.5f,length=(front-band)*.5f;
                m.Box(c+q*new Vector3(half*.955f,0,mid),new Vector3(.05f*k,half*.8f,length),Paint2,.02f*k,q);
                foreach(int s in new[]{-1,1})m.BoltRow(c+q*new Vector3(half*.955f+.025f*k,s*half*.34f,mid-length*.38f),c+q*new Vector3(half*.955f+.025f*k,s*half*.34f,mid+length*.38f),q*Vector3.right,4,.055f*k);
            }
        }

        // ---- distortion ring -------------------------------------------------------------
        /// <summary>One segment of a distortion ring, straight along X or bent a quarter turn. A glowing core
        /// runs through copper windings; clamps carry the armour on its outer side.</summary>
        static void Coil(ForgeMesh m,DriveRecipe recipe,bool bent){
            m.fine=false;
            bool close=m.Close;const float bend=4.5f;int windings=recipe.chambers;
            // Along the segment: where the core is, which way it runs and which way is outside.
            Vector3 At(float t,out Vector3 along,out Vector3 outside){
                if(!bent){along=Vector3.right;outside=Vector3.up;return new Vector3(Mathf.Lerp(-1.5f,1.5f,t),0,0);}
                float a=(180+90*t)*Mathf.Deg2Rad;outside=new Vector3(Mathf.Cos(a),Mathf.Sin(a),0);along=new Vector3(-outside.y,outside.x,0);
                return new Vector3(bend,bend,0)+outside*bend;
            }
            float length=bent?bend*Mathf.PI*.5f:3;
            void Core(int slot,float radius,float from,float to,float lift,float side){
                int steps=bent?close?14:5:1;var way=new Vector3[steps+1];
                for(int i=0;i<=steps;i++){var p=At(Mathf.Lerp(from,to,i/(float)steps),out _,out var o);way[i]=p+o*lift+Vector3.forward*side;}
                m.Pipe(slot,radius,way);
            }
            // The core stops inside the joint faces: a pipe's end is square to its last step, not to the joint.
            m.fuel=4;Core(Glow,.33f,bent?.012f:0,bent?.988f:1,0,0);m.fuel=0;
            // Windings: a copper ring and its iron keeper, the same pitch whatever the count.
            for(int i=0;i<windings;i++){
                var p=At((i+.5f)/windings,out var along,out var outside);var turn=Quaternion.LookRotation(along,outside);
                float pitch=length/windings;
                float half=pitch*.21f;m.Revolve(p,turn,Radiator,close?16:8,new[]{new Vector3(-half,.33f,1),new Vector3(-half,.585f,1),new Vector3(-half+.035f,.62f,1),new Vector3(half-.035f,.62f,1),new Vector3(half,.585f,1),new Vector3(half,.33f,1)});
                if(close){m.Revolve(p,turn,Metal,16,new[]{new Vector3(-pitch*.05f,.6f,1),new Vector3(-pitch*.05f,.655f,1),new Vector3(pitch*.05f,.655f,1),new Vector3(pitch*.05f,.6f,1)});}
                // The keeper's foot, under the armour spine.
                m.Box(p+outside*.66f,new Vector3(.62f,.2f,pitch*.3f),Armour,0,turn);
            }
            // Armour spine on the outer side, in plates with gaps so it reads as built up.
            int plates=bent?close?6:4:2;
            for(int i=0;i<plates;i++){
                var p=At((i+.5f)/plates,out var along,out var outside);var turn=Quaternion.LookRotation(along,outside);
                float span=length*(bent?close?1.16f:1.1f:1)/plates;
                m.Box(p+outside*.84f,new Vector3(1.12f,.17f,span-.06f),Paint,.05f,turn);
                foreach(int s in new[]{-1,1})m.Box(p+outside*.62f+Vector3.forward*s*.62f,new Vector3(.12f,.46f,span*(bent?.93f:1)-.1f),i%2==0?Paint:Paint2,.04f,turn);
                if(!close)continue;
                m.Box(p+outside*.94f,new Vector3(.4f,.07f,span*.6f),recipe.finish%2==0&&i%3==1?Warning:Paint2,.02f,turn);
                foreach(int s in new[]{-1,1})m.BoltRow(p+outside*.925f+Vector3.forward*s*.45f-along*span*.36f,p+outside*.925f+Vector3.forward*s*.45f+along*span*.36f,outside,2,.07f);
            }
            // Bus bars and coolant on the flanks.
            foreach(int s in new[]{-1,1}){
                Core(Metal,.055f,.03f,.97f,.3f,s*.72f);
                if(close)Core(Warning,.03f,.03f,.97f,.17f,s*.7f);
            }
            // A joint face at each end: segments meet on them, and an open end is finished by one.
            for(int end=0;end<2;end++){
                var p=At(end,out var along,out var outside);var into=end==0?along:-along;var turn=Quaternion.LookRotation(into,outside);
                m.Ring(p+into*.09f,turn,Armour,close?20:10,.3f,.76f,.17f,.03f);
                m.Ring(p+into*.24f,turn,Paint2,close?20:10,.34f,.7f,.12f,.02f);
                if(close)m.Bolts(p+into*.175f,turn,.71f,8,.06f);
            }
        }

        // ---- chemical rocket -------------------------------------------------------------
        static void Rocket(ForgeMesh m,DriveRecipe recipe,Vector3 c,float half,float front){
            m.fuel=1;bool close=m.Close;float k=half/1.5f,tail=-1.4f,back=front-(half>2?2.1f:1.45f);
            Collar(m,c,half,front,back);
            // Thrust frame: four longerons from the collar to a ring that carries the heat shield.
            float ring=tail+(back-tail)*.47f;
            foreach(int sx in new[]{-1,1})foreach(int sy in new[]{-1,1}){
                var corner=c+new Vector3(sx*half*.76f,sy*half*.76f,0);
                m.Box(corner+Vector3.forward*((ring+back)*.5f+.1f*k),new Vector3(.2f*k,.2f*k,back-ring+.3f*k),Paint2,.04f*k);
                if(!close)continue;
                m.Box(corner+Vector3.forward*(back-.08f*k),new Vector3(.34f*k,.34f*k,.1f*k),Armour,.02f*k);
                for(int i=0;i<3;i++)m.Box(corner+Vector3.forward*Mathf.Lerp(ring+.35f*k,back-.4f*k,i*.5f),new Vector3(.25f*k,.25f*k,.07f*k),Metal,.015f*k);
                // Cross bracing on the flanks only, so the machinery stays in view.
                m.Pipe(Metal,.035f*k,corner+Vector3.forward*(back-.15f*k),c+new Vector3(sx*half*.8f,0,(ring+back)*.5f));
                m.Pipe(Metal,.035f*k,corner+Vector3.forward*(ring+.1f*k),c+new Vector3(sx*half*.8f,0,(ring+back)*.5f));
            }
            if(close)foreach(int sx in new[]{-1,1})m.Box(c+new Vector3(sx*half*.8f,0,(ring+back)*.5f),new Vector3(.09f*k,.24f*k,.24f*k),Armour,.02f*k);
            m.Ring(c+Vector3.forward*ring,Ahead,Armour,close?48:16,half*.8f,half*.95f,.22f*k,.04f*k);
            m.Ring(c+Vector3.forward*(ring-.2f*k),Ahead,Paint,close?48:16,half*.84f,half*.91f,.2f*k,.03f*k);
            m.Bolts(c+Vector3.forward*(ring-.11f*k),Astern,half*.925f,32,.07f*k);
            // Armour over the top and bottom of the bay.
            foreach(int s in new[]{-1,1}){
                float length=back-ring-.12f*k,mid=(back+ring)*.5f+.05f*k;
                m.Box(c+new Vector3(0,s*half*.9f,mid),new Vector3(half*1.12f,.1f*k,length),Paint,.045f*k);
                if(!close)continue;
                m.Box(c+new Vector3(0,s*half*.94f,mid),new Vector3(half*.62f,.07f*k,length*.62f),Paint2,.03f*k);
                foreach(int e in new[]{-1,1})m.BoltRow(c+new Vector3(-half*.5f,s*(half*.9f+.05f*k),mid+e*length*.42f),c+new Vector3(half*.5f,s*(half*.9f+.05f*k),mid+e*length*.42f),Vector3.up*s,8,.06f*k);
            }
            float height=(back-tail)/4.6f;
            foreach(var bell in Bells(recipe.chambers,half))Combustor(m,recipe,recipe.chambers<2,c+new Vector3(bell.x,bell.y,0),bell.z,height,tail,back,bell.x==0?1:Mathf.Sign(bell.x));
            // Pressure bottles that spin the pumps up, strapped into the corners.
            if(close)foreach(int s in new[]{-1,1}){
                var at=c+new Vector3(s*half*.46f,-half*.62f,back-.42f*k);
                m.Ball(at,recipe.finish%2==0?Warning:Metal,.2f*k,16);m.Ring(at,Ahead,Armour,20,.195f*k,.215f*k,.05f*k,.008f*k);
                m.Pipe(Metal,.022f*k,at+Vector3.forward*.19f*k,at+Vector3.forward*.5f*k);
            }
        }
        /// <summary>Bell centres and exit radii (x, y, radius) for a chamber count.</summary>
        static Vector3[] Bells(int count,float half){
            if(count<=1)return new[]{new Vector3(0,0,half*.8f)};
            float r=count==2?.44f:count==3?.42f:.405f,spread=count==2?.46f:count==3?.5f:.44f;
            var bells=new Vector3[count];int round=count==5?4:count;
            for(int i=0;i<round;i++){
                float a=count==2?i*Mathf.PI:count==3?Mathf.PI*.5f+i*Mathf.PI*2/3:Mathf.PI*.25f+i*Mathf.PI*.5f,d=round==4?spread*1.4142f:spread;
                bells[i]=new Vector3(Mathf.Cos(a)*d*half,Mathf.Sin(a)*d*half,r*half);
            }
            if(count==5)bells[4]=new Vector3(0,0,half*.2f);
            return bells;
        }
        /// <summary>Chamber, bell, gimbal, pumps and plumbing of one thrust chamber.</summary>
        static void Combustor(ForgeMesh m,DriveRecipe recipe,bool alone,Vector3 c,float exit,float h,float tail,float back,float side){
            bool close=m.Close;float s=exit/1.2f;int sides=close?alone?40:s>.4f?32:20:14;m.fine=alone;
            float Z(float z)=>tail+(z+1.4f)*h; // written for a 1.5 m half-width engine whose collar is at 3.2
            const int steps=9;float throat=.29f*s;
            float Radius(float t)=>throat+(exit-throat)*Mathf.Pow(t,.62f);
            // Bell: milled cooling channels above, a smooth radiating skirt below.
            int split=close?6:4,count=close?steps:4;if(!close)split=2;
            Vector3 Point(float t,float inset,float dark)=>new Vector3(Mathf.Lerp(Z(1.45f),tail,t),Radius(t)-inset,dark);
            Vector3[] Wall(int from,int to){var p=new Vector3[Mathf.Abs(to-from)+1];for(int i=0;i<p.Length;i++){float t=(from+(to>from?i:-i))/(float)count;p[i]=Point(t,0,Mathf.Lerp(.6f,1,t));}return p;}
            m.Revolve(c,Ahead,Metal,sides,Wall(split,0),alone?32:s>.4f?24:16,.014f*s);
            m.Revolve(c,Ahead,Ceramic,sides,Wall(count,split));
            var inner=new Vector3[count+1];for(int i=0;i<=count;i++){float t=i/(float)count;inner[i]=Point(t,.035f*s,Mathf.Lerp(.22f,.85f,t));}
            m.Revolve(c,Ahead,Ceramic,sides,inner);
            m.Ring(c+Vector3.forward*(tail+.03f*s),Ahead,Armour,sides,exit-.04f*s,exit+.035f*s,.08f*s,.015f*s);
            m.Disc(c+Vector3.forward*(Z(1.45f)-.04f),Astern,Glow,sides,throat*.97f);
            // A hot band inside the throat, seen from behind at any angle.
            m.Revolve(c,Ahead,Glow,sides,new[]{Point(.0f,.045f*s,1),Point(.05f,.045f*s,1)});
            // Chamber, injector dome and gimbal block.
            m.Revolve(c,Ahead,recipe.finish>1?Ceramic:Metal,sides,new[]{new Vector3(Z(1.45f),throat,.6f),new Vector3(Z(1.62f),.36f*s,.8f),new Vector3(Z(1.85f),.47f*s,1),new Vector3(Z(2.35f),.47f*s,1)});
            m.Revolve(c,Ahead,Armour,sides,new[]{new Vector3(Z(2.35f),.47f*s,.7f),new Vector3(Z(2.35f),.58f*s,1),new Vector3(Z(2.47f),.58f*s,1),new Vector3(Z(2.47f),.5f*s,.8f),new Vector3(Z(2.65f),.44f*s,1),new Vector3(Z(2.8f),.28f*s,1),new Vector3(Z(2.85f),.16f*s,1),new Vector3(back+.3f*h,.16f*s,.5f)});
            if(!close||s<.4f){m.fine=true;return;}
            m.Bolts(c+Vector3.forward*Z(2.35f),Astern,.53f*s,alone?20:12,.055f*s);
            // Stiffening hoops, tightly spaced where the pressure is.
            foreach(float t in new[]{.09f,.2f,.34f,.5f,.67f})m.Hoop(c+Vector3.forward*Mathf.Lerp(Z(1.45f),tail,t),t>.6f?Armour:Metal,sides,Radius(t),Radius(t)+.055f*s,.06f*s);
            // Coolant: a manifold round the bell where the channels start, fed by a downcomer.
            float turn=split/(float)count,manifold=Mathf.Lerp(Z(1.45f),tail,turn);
            m.Torus(c+Vector3.forward*manifold,Ahead,Metal,sides,Radius(turn)+.05f*s,.075f*s,10);
            // Pumps: fuel and oxidiser, one each side, unequal as real ones are.
            for(int p=0;p<2;p++){
                float d=(p==0?1:-1)*side,size=(p==0?1:.86f)*s,x=d*.84f*s;var at=c+new Vector3(x,(p==0?.16f:-.2f)*s,0);float z=Z(p==0?2.25f:2.05f);
                var hub=at+Vector3.forward*z;
                m.Revolve(at,Ahead,p==0?Metal:Armour,alone?24:16,new[]{new Vector3(z-.52f*s,.02f,1),new Vector3(z-.5f*s,.12f*size,1),new Vector3(z-.36f*s,.15f*size,.9f),new Vector3(z-.3f*s,.25f*size,1),new Vector3(z-.12f*s,.27f*size,1),new Vector3(z-.06f*s,.18f*size,.7f),new Vector3(z+.04f*s,.18f*size,.7f),new Vector3(z+.1f*s,.23f*size,1),new Vector3(z+.3f*s,.21f*size,1),new Vector3(z+.38f*s,.12f*size,.9f)});
                m.Torus(hub-Vector3.forward*.2f*s,Ahead,p==0?Metal:Armour,alone?24:16,.24f*size,.085f*size,10);
                m.Hoop(hub-Vector3.forward*.01f*s,Metal,alone?24:16,.16f*size,.25f*size,.05f*s);m.Bolts(hub+Vector3.forward*.015f*s,Ahead,.218f*size,alone?12:8,.04f*s);
                // Suction line from the ship's tanks.
                float bore=.105f*size;m.Pipe(p==0?Paint2:Radiator,bore,hub+Vector3.forward*.34f*s,hub+Vector3.forward*(.55f*s),new Vector3(at.x+d*.02f*s,at.y,back+.28f*h));
                m.Flange(hub+Vector3.forward*.44f*s,Vector3.forward,bore,8);
                // High-pressure discharge to the injector dome.
                var volute=hub+new Vector3(-d*.06f*s,(p==0?.3f:-.3f)*size,-.2f*s);var dome=c+new Vector3(d*.3f*s,(p==0?.3f:-.3f)*s,Z(2.62f));
                m.Pipe(Metal,.062f*s,volute,volute+new Vector3(0,(p==0?.16f:-.16f)*s,0),new Vector3(volute.x,volute.y+(p==0?.16f:-.16f)*s,Z(2.72f)),dome);
                m.Flange(volute+new Vector3(0,(p==0?.06f:-.06f)*s,0),new Vector3(0,p==0?1:-1,0),.062f*s,6);
                // Turbine exhaust runs down beside the bell to its own small nozzle.
                float low=Radius(.8f)+.13f*s;float angle=Mathf.Atan2(at.y-c.y,d);
                if(p==0){
                    var end=Polar(c,angle,low+.02f*s,tail+.25f*s);
                    m.Pipe(Ceramic,.085f*s,hub-Vector3.forward*.45f*s,hub-Vector3.forward*.75f*s,Polar(c,angle,low,Z(.35f)),end);
                    m.Revolve(new Vector3(end.x,end.y,0),Ahead,Armour,16,new[]{new Vector3(end.z-.16f*s,.13f*s,1),new Vector3(end.z+.04f*s,.095f*s,1)});
                    m.Revolve(new Vector3(end.x,end.y,0),Ahead,Ceramic,16,new[]{new Vector3(end.z+.04f*s,.07f*s,.3f),new Vector3(end.z-.16f*s,.12f*s,.6f)});
                } else {
                    var joint=Polar(c,angle,Radius(turn)+.05f*s,manifold);
                    m.Pipe(Metal,.055f*s,hub-Vector3.forward*.45f*s,hub-Vector3.forward*.62f*s,Polar(c,angle,Radius(turn)+.22f*s,manifold+.35f*s),joint);
                }
            }
            // Gimbal actuators, a right angle apart.
            for(int g=0;g<2;g++){
                float a=Mathf.PI*(g==0?.5f:1.5f)+.35f*side;var top=Polar(c,a,.74f*s,Z(2.75f));var foot=Polar(c,a,Radius(.34f)+.06f*s,Mathf.Lerp(Z(1.45f),tail,.34f));
                var mid=Vector3.Lerp(top,foot,.55f);m.Pipe(Paint2,.075f*s,top,mid);m.Pipe(Metal,.036f*s,mid,foot);m.Flange(mid,foot-top,.055f*s,0);
                m.Ball(foot,Metal,.065f*s,10);m.Ball(top,Armour,.09f*s,10);
            }
            // Controller and its harness, on the side the finish picks.
            float box=(recipe.finish*.5f+.25f)*Mathf.PI;var controller=Polar(c,box,.6f*s,Z(2.05f));
            m.Box(controller,new Vector3(.16f*s,.3f*s,.36f*s),Paint,.02f*s,Quaternion.Euler(0,0,box*Mathf.Rad2Deg));
            for(int i=0;i<3;i++){
                float a=box+(i-1)*.12f;m.Pipe(i==1?Accent:Armour,.016f*s,Polar(c,a,.62f*s,Z(2.2f)),Polar(c,a,.68f*s,Z(2.5f)),Polar(c,a+.25f,.56f*s,Z(2.75f)),Polar(c,a+.25f,.5f*s,back+.28f*h));
            }
            m.fine=true;
        }

        // ---- gridded ion -----------------------------------------------------------------
        static void Ion(ForgeMesh m,DriveRecipe recipe){
            m.fuel=2;bool close=m.Close;m.fine=recipe.chambers<2;var c=Vector3.zero;const float half=1.5f,plate=-.62f;
            Collar(m,c,half,1.5f,.55f);
            // Xenon bottles and power units fill the bay between the collar and the thruster plate.
            m.Casing(c,Armour,new Section(plate+.1f,.98f,.3f,.7f),new Section(.8f,.98f,.3f,.5f));
            m.Casing(c,Paint,new Section(plate-.08f,1.33f,.36f),new Section(plate,1.4f,.36f),new Section(plate+.24f,1.4f,.36f),new Section(plate+.3f,1.33f,.36f));
            m.Casing(c,Paint2,new Section(plate+.3f,1.33f,.36f),new Section(plate+.3f,.95f,.3f,.5f));
            m.Plate(c,Armour,new Section(plate-.08f,1.33f,.36f,.8f),-1);
            for(int side=0;side<4;side++){
                var q=Quaternion.Euler(0,0,90*side);
                if(side%2==0){
                    foreach(int s in new[]{-1,1}){
                        var at=c+q*new Vector3(1.14f,s*.48f,.12f);m.Ball(at,recipe.finish%2==0?Metal:Warning,.3f,close?20:8);
                        if(!close)continue;
                        m.Ring(at,Quaternion.identity,Armour,20,.29f,.315f,.05f,.008f);
                        m.Pipe(Metal,.022f,at-Vector3.forward*.29f,at-Vector3.forward*.42f,c+q*new Vector3(1.0f,s*.2f,plate+.2f));
                    }
                } else for(int i=0;i<(close?9:3);i++)m.Box(c+q*new Vector3(1.17f,(i-(close?4:1))*(close?.22f:.7f),.1f),new Vector3(.4f,close?.035f:.09f,.74f),Radiator,0,q);
                if(!close)continue;
                m.BoltRow(c+q*new Vector3(1.24f,-1f,plate-.08f),c+q*new Vector3(1.24f,1f,plate-.08f),Vector3.back,9,.06f);
                foreach(int s in new[]{-1,1})m.Box(c+q*new Vector3(1.12f,s*1.12f,.12f),new Vector3(.13f,.13f,.95f),Paint2,.03f,q);
            }
            int n=recipe.chambers;float r=n==1?1.02f:n==4?.5f:.36f;
            for(int i=0;i<n;i++){
                float a=n==4?Mathf.PI*.25f+i*Mathf.PI*.5f:i*Mathf.PI/3;
                var at=n==1||n==7&&i==6?c:Polar(c,a,n==4?.86f:.84f,0);IonGrid(m,at,r,plate-.08f,a);
            }
        }
        static void IonGrid(ForgeMesh m,Vector3 c,float r,float z,float angle){
            bool close=m.Close;int sides=close?40:14;float lip=z-.34f*Mathf.Lerp(1,1.5f,r);
            m.Revolve(c,Ahead,Metal,sides,new[]{new Vector3(lip,r*.93f,1),new Vector3(lip,r*1.02f,1),new Vector3(lip+.05f,r*1.07f,1),new Vector3(z+.02f,r*1.12f,.7f)});
            m.Revolve(c,Ahead,Ceramic,sides,new[]{new Vector3(lip+.12f,r*.93f,.4f),new Vector3(lip,r*.93f,1)});
            // The discharge glows through two dished grids.
            m.Disc(c+Vector3.forward*(lip+.12f),Astern,Glow,sides,r*.93f);
            if(!close)return;
            int hoops=r>.7f?9:6,spokes=r>.7f?24:16;
            for(int i=1;i<=hoops;i++){float at=r*.9f*i/hoops;float dish=lip+.055f-.03f*(1-at/r);m.Revolve(c,Ahead,Armour,at/r<.5f?24:sides,new[]{new Vector3(dish,at-r*.022f,1),new Vector3(dish,at+r*.022f,1)});}
            for(int i=0;i<spokes;i++){float a=i*Mathf.PI*2/spokes;m.Box(Polar(c,a,r*.52f,lip+.05f),new Vector3(r*.8f,r*.03f,.018f),Armour,0,Quaternion.Euler(0,0,a*Mathf.Rad2Deg));}
            // Magnet cans round the discharge chamber.
            for(int i=0;i<10;i++){float a=(i+.5f)*Mathf.PI*.2f;m.Box(Polar(c,a,r*1.1f,(lip+z)*.5f+.03f),new Vector3(.07f,r*.3f,.15f),Paint2,.012f,Quaternion.Euler(0,0,a*Mathf.Rad2Deg));}
            m.Bolts(c+Vector3.forward*lip,Astern,r*.975f,20,.03f);
            // Neutraliser: a hollow cathode leaning over the beam edge.
            var root=Polar(c,angle,r*1.2f,z-.02f);var tip=Polar(c,angle,r*1.13f,lip-.17f);
            m.Pipe(Paint2,.045f,root,Polar(c,angle,r*1.24f,lip),tip);m.Ball(tip,Glow,.03f,8);
        }

        // ---- fusion torch ----------------------------------------------------------------
        // A caged singularity: a dark ball in a stack of gimballed rings, held by four pylons over a service deck.
        /// <summary>The fold core without what turns inside it.</summary>
        internal const string FoldFrame="fold-frame";
        internal static readonly Vector3 FoldCentre=new Vector3(3,2.1f,3);
        /// <summary>Nothing that turns may reach further than this from the centre.</summary>
        internal const float FoldReach=3.4f;
        /// <summary>How one link is carried by the one outside it: on trunnions across its own X axis, which sit on the
        /// carrier's Y axis. The outermost hangs between two pylons.</summary>
        internal static Quaternion FoldJoint(int link,float angle)=>(link==0?Quaternion.Euler(0,45,0):Quaternion.Euler(0,0,90))*Quaternion.Euler(angle,0,0);
        internal static float FoldRestAngle(int link)=>24+link*37;
        static Quaternion FoldRest(int link){var q=Quaternion.identity;for(int i=0;i<=link;i++)q*=FoldJoint(i,FoldRestAngle(i));return q;}
        static float FoldRadius(int link,int rings)=>Mathf.Lerp(2.85f,1.5f,link/(rings-1f));
        /// <summary>One turning piece of the cage in its own frame, outermost first; the last is the core itself.</summary>
        internal static void FoldLink(ForgeMesh m,int link,int rings,Vector3 c,Quaternion q){
            m.fuel=4;bool close=m.Close;int sides=close?48:16;
            void Trunnions(float from,float to){foreach(int side in new[]{-1,1}){var axis=q*Vector3.right*side;m.Pipe(Metal,.085f,c+axis*from,c+axis*to);}}
            if(link==rings){
                // Black, with a lit equator where the field meets the cage.
                m.Ball(c,Armour,.86f,close?32:12);m.Torus(c,q*Quaternion.Euler(0,90,0),Glow,sides,1.06f,.07f,close?10:6);
                Trunnions(.8f,FoldRadius(rings-1,rings)+.04f);return;
            }
            float gap=1.35f/(rings-1),r=FoldRadius(link,rings),w=Mathf.Min(Mathf.Lerp(.34f,.2f,link/(rings-1f)),gap*.5f),block=Mathf.Min(.18f,gap*.35f);
            m.Ring(c,q,link%2==0?Paint2:Metal,sides,r,r+w,w*1.25f,.05f);
            m.Ring(c,q,Armour,sides,r-.05f,r+.02f,w*.8f,.02f);
            m.Revolve(c,q,Glow,sides,new[]{new Vector3(w*.16f,r-.06f,1),new Vector3(-w*.16f,r-.06f,1)});
            int blocks=close?12:4;
            for(int j=0;j<blocks;j++){
                float a=(j+.5f)*Mathf.PI*2/blocks;var at=c+q*new Vector3(Mathf.Cos(a)*(r+w),Mathf.Sin(a)*(r+w),0);
                m.Box(at,new Vector3(block,.5f,w*1.5f),j%3==0?Accent:Armour,.03f,q*Quaternion.Euler(0,0,a*Mathf.Rad2Deg));
            }
            if(close)m.Bolts(c+q*(Vector3.back*w*.63f),q*Quaternion.Euler(0,180,0),r+w*.5f,24,.06f);
            Trunnions(r+w*.5f,link==0?3.76f:FoldRadius(link-1,rings)+.04f);
        }
        static void FoldCage(ForgeMesh m,DriveRecipe recipe){
            m.fuel=4;bool close=m.Close;var c=new Vector3(3,2.1f,3);int sides=close?48:16;
            var upright=Quaternion.Euler(-90,0,0);var floor=new Vector3(3,-1.5f,3);
            // A shallow dish on the spine: the turning cage sweeps a whole sphere, so nothing stands up into it.
            m.Revolve(floor,upright,Armour,close?24:8,new[]{new Vector3(.75f,2.56f,.8f),new Vector3(.3f,1.5f,.7f),new Vector3(.12f,.7f,.6f),new Vector3(.1f,.02f,.5f)});
            m.Revolve(floor,upright,Armour,8,new[]{new Vector3(0,3.1f,.7f),new Vector3(.35f,3.1f,1),new Vector3(.75f,2.5f,1)});
            m.Ring(floor+Vector3.up*.16f,upright,Glow,close?24:8,.5f,.62f,.08f,.02f);
            // An armoured well: the cage sits down inside the hull line instead of standing on it.
            m.Revolve(floor,upright,Paint,close?48:16,new[]{new Vector3(0,4.42f,.5f),new Vector3(.55f,4.46f,.8f),new Vector3(1.5f,4.36f,1),new Vector3(2.3f,4.08f,1)});
            m.Revolve(floor,upright,Paint2,close?48:16,new[]{new Vector3(2.3f,4.14f,1),new Vector3(2.62f,4.02f,1),new Vector3(2.66f,3.72f,1)});
            m.Revolve(floor,upright,Armour,close?48:16,new[]{new Vector3(2.66f,3.72f,.9f),new Vector3(2.3f,3.55f,.7f),new Vector3(.5f,3.5f,.4f),new Vector3(.3f,.6f,.4f)});
            for(int j=0;j<(close?16:8);j++){
                float a=(j+.5f)*Mathf.PI*2/(close?16:8);var turn=Quaternion.Euler(0,-a*Mathf.Rad2Deg+90,0);var o=new Vector3(Mathf.Cos(a),0,Mathf.Sin(a));
                m.Box(floor+o*4.3f+Vector3.up*1.35f,new Vector3(.26f,2.1f,.2f),Paint2,.05f,turn*Quaternion.Euler(-9,0,0));
                if(close&&j%2==0)m.Box(floor+o*3.86f+Vector3.up*2.7f,new Vector3(.34f,.07f,.1f),Lamp,.02f,turn);
            }
            // Gimbal rings and the core. On a flying ship they are separate pieces that turn.
            if(recipe.part!=FoldFrame)for(int i=0;i<=recipe.chambers;i++)FoldLink(m,i,recipe.chambers,c,FoldRest(i));
            // Pylons at the corners lean in to hold the outer ring's bearings.
            for(int k=0;k<4;k++){
                var turn=Quaternion.Euler(0,45+90*k,0);var o=turn*Vector3.forward;
                Vector3 foot=floor+o*3.95f+Vector3.up*1.6f,knee=c+o*4.1f+Vector3.down*.95f,head=c+o*3.95f+Vector3.up*(k%2==0?.25f:-.1f);
                m.Pipe(Paint,close?.22f:.24f,foot,knee,head);
                m.Box(head,new Vector3(.62f,.9f,.5f),Paint2,.06f,turn);m.Box(knee,new Vector3(.5f,.5f,.5f),Armour,.06f,turn);
                if(!close)continue;
                m.Pipe(Accent,.05f,foot+turn*Vector3.right*.34f,knee+turn*Vector3.right*.32f,head+turn*Vector3.right*.28f+Vector3.down*.3f);
                m.Pipe(Metal,.045f,foot-turn*Vector3.right*.34f,knee-turn*Vector3.right*.32f,head-turn*Vector3.right*.28f+Vector3.down*.3f);
                m.Flange(foot,Vector3.up,.22f,8);
                m.BoltRow(head+turn*new Vector3(-.2f,.3f,.27f),head+turn*new Vector3(.2f,.3f,.27f),o,3,.07f);
                m.Box(head+Vector3.up*.52f,new Vector3(.16f,.14f,.16f),Lamp,.02f,turn);
            }
            if(!close)return;
            // Inside the well: a grated walkway and the feeds that climb to the bearings.
            m.Ring(floor+Vector3.up*1.05f,upright,Metal,32,2.6f,3.5f,.08f,.02f);
            for(int j=0;j<12;j++){float a=(j+.5f)*Mathf.PI/6;var o=new Vector3(Mathf.Cos(a),0,Mathf.Sin(a));m.Pipe(j%3==0?Accent:Metal,.06f,floor+o*2.3f+Vector3.up*.4f,floor+o*3.3f+Vector3.up*.7f,floor+o*3.42f+Vector3.up*2.3f);}
        }
        static void Fusion(ForgeMesh m,DriveRecipe recipe,Vector3 c){
            m.fuel=3;bool close=m.Close;const float half=3,front=10.5f,back=8.7f;int sides=close?56:16;
            Collar(m,c,half,front,back);
            // Reaction vessel: a torus wrapped in field coils, with the fuel injector through its middle.
            const float core=7.1f,major=1.62f,minor=.62f;
            m.Torus(c+Vector3.forward*core,Ahead,recipe.finish%2==0?Metal:Ceramic,sides,major,minor,close?16:8);
            int coils=close?14:7;
            for(int i=0;i<coils;i++){
                float a=i*Mathf.PI*2/coils;var at=Polar(c,a,major,core);var tangent=new Vector3(-Mathf.Sin(a),Mathf.Cos(a),0);
                m.Ring(at,Quaternion.LookRotation(tangent,Vector3.forward),Paint2,close?24:8,minor+.02f,minor+.2f,.24f,.05f);
                if(!close)continue;
                m.Box(Polar(c,a,major+minor+.22f,core),new Vector3(.16f,.34f,.5f),Armour,.03f,Quaternion.Euler(0,0,a*Mathf.Rad2Deg));
                m.BoltRow(Polar(c,a,major+minor+.3f,core-.16f),Polar(c,a,major+minor+.3f,core+.16f),new Vector3(Mathf.Cos(a),Mathf.Sin(a),0),2,.08f);
                if(i%2==0){// Superconductor chill lines back to the ship.
                    float b=a+Mathf.PI/coils;m.Pipe(Metal,.05f,Polar(c,b,major+.5f,core+.45f),Polar(c,b,major+.62f,core+1),Polar(c,b,major+.62f,back+.5f));m.Flange(Polar(c,b,major+.62f,core+1.25f),Vector3.forward,.05f,6);
                }
            }
            m.Revolve(c,Ahead,Armour,close?32:10,new[]{new Vector3(4.7f,.42f,.6f),new Vector3(5.1f,.72f,.8f),new Vector3(5.9f,.8f,.8f),new Vector3(6.3f,.55f,.6f),new Vector3(7.9f,.55f,.5f),new Vector3(8.2f,.8f,.7f),new Vector3(back+.5f,.8f,.5f)});
            // Magnetic nozzle: nothing touches the plume, so the bell is only a stack of field rings.
            int rings=recipe.chambers;var z=new float[rings];var r=new float[rings];
            for(int i=0;i<rings;i++){float t=i/(rings-1f);z[i]=Mathf.Lerp(5.1f,-1.12f,t);r[i]=Mathf.Lerp(1.15f,2.62f,Mathf.Pow(t,.75f));}
            for(int i=0;i<rings;i++){
                float w=Mathf.Lerp(.3f,.42f,i/(rings-1f));var at=c+Vector3.forward*z[i];
                m.Ring(at,Ahead,i%2==0?Paint:Paint2,sides,r[i]-.02f,r[i]+w*.72f,w,.07f);
                float b=w*.62f;m.Revolve(at,Ahead,Ceramic,sides,new[]{new Vector3(-b,r[i]-.12f,.8f),new Vector3(-b,r[i]+.02f,1),new Vector3(-b+.1f,r[i]+.02f,.8f)});m.Revolve(at,Ahead,Ceramic,sides,new[]{new Vector3(b,r[i]+.02f,.8f),new Vector3(b,r[i]-.12f,.8f),new Vector3(-b,r[i]-.12f,1)});
                m.Revolve(at,Ahead,Glow,sides,new[]{new Vector3(w*.14f,r[i]-.13f,1),new Vector3(-w*.14f,r[i]-.13f,1)});
                if(!close)continue;
                m.Bolts(at-Vector3.forward*w*.5f,Astern,r[i]+w*.4f,24,.075f,.5f);
                for(int j=0;j<8;j++){float a=(j+.5f)*Mathf.PI*.25f;m.Box(Polar(c,a,r[i]+w*.74f,z[i]),new Vector3(.12f,.42f,w*1.12f),Armour,.03f,Quaternion.Euler(0,0,a*Mathf.Rad2Deg));}
            }
            // Eight rails hold the stack in tension; conductors follow every other one.
            for(int j=0;j<8;j++){
                float a=j*Mathf.PI*.25f;var rail=new Vector3[rings+1];rail[0]=Polar(c,a,2.5f,back+.2f);
                for(int i=0;i<rings;i++)rail[i+1]=Polar(c,a,r[i]+.3f,z[i]);
                m.Pipe(Metal,.085f,rail);
                if(!close)continue;
                float b=a+.13f;var wire=new Vector3[rings+1];wire[0]=Polar(c,b,2.42f,back+.2f);for(int i=0;i<rings;i++)wire[i+1]=Polar(c,b,r[i]+.33f,z[i]);
                m.Pipe(j%2==0?Accent:Armour,.04f,wire);
            }
            // Throat plug, white hot when lit.
            m.Revolve(c,Ahead,Ceramic,close?32:10,new[]{new Vector3(3.9f,.02f,1),new Vector3(4.15f,.2f,.9f),new Vector3(4.72f,.42f,.7f)});
            m.Revolve(c,Ahead,Glow,close?32:10,new[]{new Vector3(4.74f,.46f,1),new Vector3(4.74f,.98f,1)});
            m.Revolve(c,Ahead,Glow,close?32:10,new[]{new Vector3(4.73f,.98f,1),new Vector3(4.73f,.46f,1)});
            // Heat leaves by finned radiators on the diagonals.
            for(int j=0;j<4;j++){
                var q=Quaternion.Euler(0,0,45+90*j);
                m.Box(c+q*new Vector3(2.95f,0,5.6f),new Vector3(.22f,.3f,4.6f),Paint2,.05f,q);
                int fins=close?15:4;
                for(int i=0;i<fins;i++)m.Box(c+q*new Vector3(3.15f,0,Mathf.Lerp(3.5f,7.7f,i/(fins-1f))),new Vector3(.4f,1.15f,close?.06f:.2f),Radiator,0,q);
                if(!close)continue;
                foreach(int s in new[]{-1,1}){m.Pipe(Metal,.045f,c+q*new Vector3(3.02f,s*.24f,3.4f),c+q*new Vector3(3.02f,s*.24f,8.2f),c+q*new Vector3(2.6f,s*.24f,8.5f),c+q*new Vector3(2.45f,s*.24f,back+.3f));}
                // Capacitor bank that fires the ignition pulse.
                for(int i=0;i<3;i++){var at=c+q*new Vector3(1.75f,(i-1)*.36f,0);m.Revolve(at,Ahead,i==1?Accent:Paint,16,new[]{new Vector3(8.0f,.02f,1),new Vector3(8.0f,.12f,1),new Vector3(8.04f,.15f,1),new Vector3(back+.4f,.15f,.6f)});m.Bolt(at+Vector3.forward*8f,Vector3.back,.09f);}
            }
        }
    }
}
