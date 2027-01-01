using System;
using UnityEngine;
using static MassiveArmy.Planetary.ForgeSlot;
namespace MassiveArmy.Planetary {
    /// <summary>Material slots of ShipHull.shader.</summary>
    internal static class ForgeSlot {
        internal const int Paint=0,Paint2=1,Accent=2,Armour=3,Metal=4,Ceramic=5,Lamp=6,Warm=7,DarkGlass=8,Radiator=9,Warning=10,Drive=11,Glass=12,Ivory=13,Shell=14,Deck=15;
        internal static Vector3 V(double x,double y,double z)=>new Vector3((float)x,(float)y,(float)z);
        internal static readonly int[] Sides={-1,1};
    }

    /// <summary>Fittings shared by every part, so all of them read as built by the same yard.
    /// On a room's inner wall the viewer looks along +Z, so faces there are built towards -Z.</summary>
    internal static class ForgeKit {
        internal static void Pipe(ForgeSheet p,Vector3 a,Vector3 b,double radius=.035,int slot=Metal,int clamps=2){
            p.Tube(a,b,radius,radius,slot,radius>.05?8:6,false);var step=(b-a).normalized*(float)(radius*1.3);
            for(int i=0;i<clamps;i++){var mid=Vector3.Lerp(a,b,(i+.5f)/clamps);p.Tube(mid-step,mid+step,radius*1.55,radius*1.55,Armour,6);}
        }
        internal static void Disc(ForgeSheet p,double u,double v,double r0,double r1,double w0,double w1,int slot,int sides=16)=>p.Tube(u,v,w0,u,v,w1,r0,r1,slot,sides);
        internal static void Hoop(ForgeSheet p,double u,double v,double radius,double thick,double w,int slot,int sides=24){
            if(!p.Close)sides=10;int round=p.Close?6:4;var rings=new Vector3[sides+1][];
            for(int i=0;i<=sides;i++){double a=Math.PI*2*i/sides;rings[i]=new Vector3[round];
                for(int k=0;k<round;k++){double b=Math.PI*2*k/round,r=radius+Math.Cos(b)*thick;rings[i][k]=V(u+Math.Cos(a)*r,v+Math.Sin(a)*r,w+Math.Sin(b)*thick);}}
            p.Loft(rings,slot,0,false,false);
        }
        internal static void Grille(ForgeSheet p,double u,double v,double w,double hu,double hv,int side,int slats=5){
            p.Box(u,v,w,hu*2,hv*2,.02,Armour);
            for(int i=0;i<slats;i++)p.Box(u,v-hv+(i+.5)*2*hv/slats,w+side*.016,hu*1.8,hv*.7/slats,.016,Metal);
        }
        internal static void Gauge(ForgeSheet p,double u,double v,double w,double radius,int side,double turn){
            p.Tube(u,v,w,u,v,w+side*.025,radius,radius,Metal,12);p.Tube(u,v,w+side*.025,u,v,w+side*.03,radius*.8,radius*.8,Ceramic,12);
            // Graduations round the lower rim, and the needle.
            for(int i=0;i<7;i++){double a=-.6+i*.72;p.Box(u+Math.Cos(a)*radius*.62,v+Math.Sin(a)*radius*.62,w+side*.032,radius*.1,radius*.1,.004,i>5?Warning:Ivory);}
            p.Tube(u,v,w+side*.036,u+Math.Cos(turn)*radius*.68,v+Math.Sin(turn)*radius*.68,w+side*.036,radius*.07,radius*.04,Warm,4);
        }
        internal static void Switches(ForgeSheet p,double u,double v,double w,int count,int side,int lit=2){
            // A backing strip, then collared toggles thrown one way or the other, each with its lamp.
            p.Box(u,v,w+side*.006,count*.085+.03,.17,.012,Armour);
            for(int i=0;i<count;i++){
                double x=u+(i-(count-1)*.5)*.085,throwTo=i%3==lit?.03:-.03;
                p.Tube(x,v-.03,w+side*.01,x,v-.03,w+side*.024,.022,.018,Metal,6);p.Tube(x,v-.03,w+side*.02,x,v-.03+throwTo*.6,w+side*.042,.006,.009,Ivory,5);
                p.Box(x,v+.055,w+side*.016,.03,.018,.01,i%3==lit?Warm:i%5==1?Warning:Metal);
            }
        }
        /// <summary>A lit instrument face: header rule, bar graph and a trace.</summary>
        internal static void Readout(ForgeSheet p,double u,double v,double w,double hu,double hv,int seed){
            void Mark(double x,double y,double sx,double sy,int slot)=>p.Face(slot,Vector3.back,V(x-sx*.5,y-sy*.5,w-.003),V(x+sx*.5,y-sy*.5,w-.003),V(x+sx*.5,y+sy*.5,w-.003),V(x-sx*.5,y+sy*.5,w-.003));
            Mark(u,v+hv*.74,hu*1.7,hv*.09,Warm);
            for(int i=0;i<6;i++){double tall=hv*(.18+.62*((i*7+seed*5)%9)/9);Mark(u-hu*.78+i*hu*.17,v-hv*.78+tall*.5,hu*.09,tall,(i+seed)%4!=0?Warm:Warning);}
            Vector3 At(int i)=>V(u+hu*(.14+.14*i),v+hv*(-.45+.8*((i*5+seed*3)%7)/7),w);
            for(int i=0;i<5;i++)p.Tube(At(i),At(i+1),hv*.035,hv*.035,Lamp,3,false);
            for(int i=0;i<3;i++)Mark(u+hu*(.2+.26*i),v-hv*.72,hu*.14,hv*.14,i==seed%3?Lamp:Armour);
        }
        internal static void Vents(ForgeSheet p,double x,double y,double z,double w,double h,double d,int count,int slot=Armour){
            p.Box(x,y,z,w,h,d,slot,.03);for(int i=0;i<count;i++)p.Box(x,y+h*.6,z-d*.5+(i+.5)*d/count,w*.86,h*.5,d/count*.45,Metal);
        }
        internal static void Stripe(ForgeSheet p,Vector3 a,Vector3 b,double width=.16,int slot=Warning)=>p.Tube(a,b,width*.5,width*.5,slot,6);
        internal static void Plate(ForgeSheet p,double u,double v,double hu,double hv,int slot=Paint,double top=1.53,double cut=.14)=>p.Pad(u,v,hu,hv,1.43,top,slot,cut,.05);
        internal static void Chevrons(ForgeSheet p,double u,double v,int count,double w){
            for(int i=0;i<count;i++){double x=u+(i-(count-1)*.5)*.19;p.Face(Accent,Vector3.forward,V(x-.09,v-.07,w),V(x-.01,v-.07,w),V(x+.09,v+.07,w),V(x+.01,v+.07,w));}
        }
        /// <summary>A profile across the wall, run along it.</summary>
        internal static void Rail(ForgeSheet p,int slot,double bevel,double half,params (double v,double w)[] profile){
            Vector3[] End(double u)=>Array.ConvertAll(profile,q=>V(u,q.v,q.w));p.Loft(new[]{End(-half),End(half)},slot,bevel);
        }
    }

    /// <summary>Rooms: an outer skin, a lining for each kind of neighbour, and what the room is for.</summary>
    internal static class ShipForgeRooms {
        internal static readonly string[] Names={"corridor","habitat","quarters","cockpit","bridge","engineering","cargo","airlock","shaft","reactor","hatch","garage","stairs","navroom","station"};
        static readonly string[] faces={"+x","-x","+y","-y","+z","-z"};

        internal static void Make(ForgePart part,string room){
            if(part.close)Furniture(part.On().Inside(),room);
            foreach(string face in faces){
                bool side=face[1]!='y';ForgeSheet On(int show)=>part.On(show,face,true);
                if(room=="hatch"&&face=="-z"){HatchFrame(On(ForgeShow.Exposed));Liner(On(ForgeShow.Covered),room);Doorway(On(ForgeShow.Doorway));continue;}
                if(room=="garage"&&face=="+z"){BayMouth(On(ForgeShow.Exposed));Liner(On(ForgeShow.Covered),room);Doorway(On(ForgeShow.Doorway));continue;}
                if(room=="garage"&&face=="+y"){Skin(On(ForgeShow.Skin),room,face);Ceiling(On(ForgeShow.Exposed),room);var c=On(ForgeShow.Covered);c.Inside();c.Box(0,0,1.55,3,3,.08,Shell);
                    if(c.Close){
                        // Pressed panels between deep beams, with the lamp hung in a tray.
                        foreach(int s in Sides){c.Pad(s*.72,0,.62,1.34,1.52,1.47,Ivory,.16,.03);c.Box(s*1.44,0,1.46,.12,3,.14,Metal,.02);}
                        c.Box(0,0,1.5,1.1,.3,.05,Armour,.01);c.Box(0,0,1.468,.9,.14,.02,Warm);foreach(int s in Sides)ForgeKit.Pipe(c,V(-1.5,s*1.2,1.45),V(1.5,s*1.2,1.45),.03,s>0?Radiator:Metal,2);
                    }
                    continue;}
                if(room=="station"&&!face.EndsWith("z")&&side){
                    var p=On(ForgeShow.Exposed);Frame(p);LowerStrake(p);foreach(int s in Sides)p.Box(s*1.38,0,1.2,.26,2.5,.12,Ivory,.03);p.Box(0,-.8,1.34,2.6,1,.2,Ivory,.04);p.Box(0,1.1,1.34,2.6,.44,.2,Ivory,.04);p.Box(0,-.3,1.22,2.6,.07,.06,Metal);
                    foreach(int s in Sides)p.Box(s*.46,.29,1.45,.09,1.2,.08,Ivory);p.Box(0,.29,1.42,2.56,1.18,.03,Glass);
                    p.Face(DarkGlass,Vector3.forward,V(-1.28,-.3,1.4),V(1.28,-.3,1.4),V(1.28,.88,1.4),V(-1.28,.88,1.4));Liner(On(ForgeShow.Covered),room);continue;
                }
                if(room=="cockpit"&&face=="+z"){
                    var p=On(ForgeShow.Exposed);Frame(p);foreach(int s in Sides)p.Box(s*.46,0,1.45,.08,2.56,.08,Metal);
                    p.Box(0,-.98,1.38,2.56,.6,.2,Paint,.04);p.Box(0,.24,1.42,2.56,1.92,.03,Glass);Liner(On(ForgeShow.Covered),room);continue;
                }
                Skin(On(ForgeShow.Skin),room,face);
                if(side){
                    Liner(On(ForgeShow.Exposed),room);Liner(On(ForgeShow.Covered),room);Doorway(On(ForgeShow.Doorway));
                } else foreach(int show in new[]{ForgeShow.Exposed,ForgeShow.Covered})if(face=="-y")Floor(On(show),room);else Ceiling(On(show),room);
            }
        }

        // ---------------------------------------------------------------- outside
        static void Frame(ForgeSheet p){
            foreach(int s in Sides){
                p.Box(0,s*1.39,1.37,2.45,.22,.26,Armour,.04);p.Box(s*1.39,0,1.37,.22,2.45,.26,Armour,.04);
                foreach(int t in Sides)p.Pad(s*1.33,t*1.33,.15,.15,1.24,1.49,Paint2,.1);
            }
        }
        // The flank is one continuous section: a flared lower strake, a sunk equipment belt and a shoulder that
        // rolls in to the roof. It runs edge to edge, so a row of rooms reads as a single fuselage.
        const double Edge=1.488;
        static void LowerStrake(ForgeSheet p)=>ForgeKit.Rail(p,Paint,.03,Edge,(-1.5,1.4),(-1.42,1.52),(-1.08,1.74),(-.7,1.76),(-.6,1.68),(-.6,1.4));
        static void Shoulder(ForgeSheet p)=>ForgeKit.Rail(p,Paint,.03,Edge,(.6,1.4),(.6,1.68),(.7,1.76),(1.0,1.72),(1.32,1.56),(1.5,1.36));
        static void Flank(ForgeSheet p){
            p.Face(Armour,Vector3.forward,V(-1.5,-1.5,1.43),V(1.5,-1.5,1.43),V(1.5,1.5,1.43),V(-1.5,1.5,1.43));LowerStrake(p);Shoulder(p);if(!p.Close)return;
            foreach(int s in Sides){
                // Clamps at each frame tie the strakes together across the belt.
                p.Pad(s*1.41,0,.075,.66,1.43,1.72,Paint2,.05,.03);
                foreach(double v in new[]{-.82,.84})ForgeKit.Disc(p,s*1.34,v,.024,.02,1.72,1.77,Metal,6);
            }
        }
        /// <summary>Roof and belly: two long clean plates with a service channel between them.</summary>
        static void Deckhead(ForgeSheet p,string room,bool top){
            p.Face(Armour,Vector3.forward,V(-1.5,-1.5,1.43),V(1.5,-1.5,1.43),V(1.5,1.5,1.43),V(-1.5,1.5,1.43));
            foreach(int s in Sides){
                Vector3[] End(double v)=>new[]{V(s*.24,v,1.42),V(s*.24,v,1.55),V(s*.3,v,1.6),V(s*1.2,v,1.58),V(s*1.5,v,1.4)};
                p.Loft(new[]{End(-Edge),End(Edge)},top?Paint:Paint2,.02);
            }
            if(!p.Close)return;
            if(!top){for(int i=0;i<3;i++)p.Box(0,-1+i,1.48,.44,.16,.08,Metal,.02);return;}
            foreach(int s in Sides)ForgeKit.Pipe(p,V(s*.1,-1.5,1.49),V(s*.1,1.5,1.49),.042,s>0?Radiator:Metal,0);
            foreach(double v in new[]{-.9,.6})p.Pad(0,v,.22,.12,1.43,1.6,Paint2,.05,.03);
            if(room=="engineering"||room=="reactor"||room=="cargo")ForgeKit.Grille(p,.78,0,1.59,.3,.62,1,8);
            else p.Pad(.78,.1,.3,.5,1.57,1.615,Paint,.1,.03);
            foreach(int t in Sides)ForgeKit.Disc(p,-1.05,t*1.3,.03,.024,1.57,1.605,Metal,6);
        }
        static void Window(ForgeSheet p,double u,double v,double hu,double hv){
            Vector3[] Ring(double grow,double w,double cut)=>ForgeSheet.Octagon(u,v,hu+grow,hv+grow,cut,w);var toward=Vector3.forward;
            p.Loft(new[]{Ring(.14,1.42,.2),Ring(.1,1.66,.18)},Paint2,0,false,false,toward);p.Loft(new[]{Ring(.1,1.66,.18),Ring(.03,1.68,.15)},Paint2,0,false,false,toward);
            p.Loft(new[]{Ring(.03,1.68,.15),Ring(0,1.5,.13)},Armour,0,false,false,toward);p.Face(DarkGlass,toward,Ring(0,1.5,.13));
            // The lit cabin behind: ceiling fittings seen through the glass, not a glowing pane.
            p.Box(u,v+hv*.5,1.505,hu*1.5,hv*.22,.008,Warm);p.Box(u-hu*.35,v-hv*.35,1.505,hu*.5,hv*.3,.008,Shell);
            int bars=Math.Max(1,(int)(hu/.3));for(int i=1;i<bars;i++)p.Box(u-hu+2*hu*i/bars,v,1.55,.045,hv*2,.09,Armour);
        }
        static void Skin(ForgeSheet p,string room,string face){
            if(face[1]=='y'){Deckhead(p,room,face=="+y");return;}
            Flank(p);bool lived=room=="habitat"||room=="quarters"||room=="bridge"||room=="cockpit"||room=="navroom";
            if(!p.Close){p.Pad(0,0,1.2,.5,1.43,1.54,lived?DarkGlass:Paint2,.12,0);return;}
            switch(room){
                case "habitat":case "bridge":case "cockpit":Window(p,0,.04,1.02,.34);break;
                case "quarters":foreach(int s in Sides)Window(p,s*.6,.04,.4,.34);break;
                case "navroom":Window(p,-.42,.04,.62,.34);p.Pad(.82,0,.36,.5,1.43,1.6,Paint,.12,.04);ForgeKit.Disc(p,.82,.08,.17,.13,1.58,1.68,Armour,12);ForgeKit.Disc(p,.82,.08,.09,.06,1.66,1.72,DarkGlass,12);break;
                case "engineering":
                    // Heat exchanger: raked copper vanes behind a frame.
                    p.Pad(0,0,1.24,.54,1.43,1.47,Metal,.1,.02);for(int i=0;i<15;i++){double u=-1.05+i*.15;p.Tube(u-.03,-.46,1.53,u+.03,.46,1.53,.035,.035,Radiator,4,false);}
                    foreach(int s in Sides)p.Box(0,s*.5,1.56,2.4,.09,.2,Paint2,.03);p.Box(0,0,1.58,2.4,.06,.06,Paint2);break;
                case "reactor":
                    p.Pad(0,0,1.24,.54,1.43,1.5,Paint2,.12,.03);ForgeKit.Disc(p,0,0,.5,.44,1.48,1.64,Paint,24);ForgeKit.Hoop(p,0,0,.36,.045,1.64,Accent);ForgeKit.Disc(p,0,0,.24,.2,1.6,1.7,Armour,16);ForgeKit.Disc(p,0,0,.13,.1,1.68,1.72,Warm,12);
                    foreach(int s in Sides){for(int i=0;i<3;i++)ForgeKit.Pipe(p,V(s*.5,-.24+i*.24,1.56),V(s*1.3,-.24+i*.24,1.56),.05,i==1?Radiator:Metal,1);}break;
                case "airlock":
                    p.Pad(0,0,1.24,.54,1.43,1.5,Paint2,.12,.03);ForgeKit.Disc(p,0,0,.54,.48,1.48,1.62,Paint,24);ForgeKit.Hoop(p,0,0,.4,.04,1.62,Accent);p.Tube(-.24,0,1.67,.24,0,1.67,.03,.03,Metal,8);p.Tube(0,-.24,1.67,0,.24,1.67,.03,.03,Metal,8);
                    foreach(int s in Sides){p.Tube(s*.95,-.36,1.6,s*.95,.36,1.6,.028,.028,Warning,8);foreach(int t in Sides)p.Tube(s*.95,t*.36,1.6,s*.95,t*.36,1.48,.028,.028,Warning,8);}break;
                case "cargo":case "hatch":case "garage":case "stairs":
                    // A pressed freight door on hinge barrels.
                    foreach(int s in Sides){p.Pad(s*.6,0,.57,.52,1.43,1.56,Paint2,.1,.04);for(int i=0;i<3;i++)p.Pad(s*.6,-.3+i*.3,.44,.095,1.55,1.61,Paint,.05,.03);p.Tube(s*1.24,-.4,1.56,s*1.24,.4,1.56,.05,.05,Metal,8);}
                    p.Tube(0,-.44,1.57,0,.44,1.57,.035,.035,Metal,8);break;
                default:
                    p.Pad(-.5,0,.72,.5,1.43,1.57,Paint,.12,.04);ForgeKit.Disc(p,-.95,.2,.09,.07,1.56,1.6,Armour,12);ForgeKit.Grille(p,.62,.2,1.46,.42,.2,1,5);
                    foreach(double v in new[]{-.14,-.3,-.44})ForgeKit.Pipe(p,V(.26,v,1.5),V(1.3,v,1.5),.045,v<-.4?Radiator:Metal,2);break;
            }
        }

        // ---------------------------------------------------------------- inside
        static void Liner(ForgeSheet p,string room){
            p.Inside();p.Face(Shell,Vector3.back,V(-1.5,-1.3,1.25),V(1.5,-1.3,1.25),V(1.5,1.3,1.25),V(-1.5,1.3,1.25));
            if(!p.Close){p.Face(Shell,Vector3.forward,V(-1.3,-1.3,1.31),V(1.3,-1.3,1.31),V(1.3,1.3,1.31),V(-1.3,1.3,1.31));return;}
            bool command=room=="bridge"||room=="cockpit"||room=="station";
            if(command){
                foreach(var (v,hv,slot,cut) in new[]{(.34,.64,Ivory,.24),(-.82,.4,Shell,.12)}){p.Pad(0,v,1.3,hv,1.26,1.195,slot,cut,.045);foreach(int s in Sides)p.Pad(s*.64,v,.58,hv-.09,1.2,1.178,slot,cut*.6,.03);}
                p.Box(0,1.14,1.2,1.9,.06,.05,Warm);ForgeKit.Rail(p,Armour,.02,1.5,(1.02,1.29),(1.3,1.158),(1.44,1.158),(1.44,1.29));
            } else {
                // The wall leans in overhead, so a room is an octagon in section. Everything below head height stays clear.
                foreach(int s in Sides)for(int i=0;i<4;i++)p.Pad(s*.665,-.355+i*.282,.635,.137,1.26,1.188,Ivory,.07,.05);
                ForgeKit.Rail(p,Shell,.02,1.5,(-1.26,1.27),(-1.26,1.18),(-.62,1.18),(-.55,1.27));
                ForgeKit.Rail(p,Ivory,.02,1.5,(.68,1.28),(.68,1.21),(1.24,.74),(1.3,.74),(1.3,1.28));
                Vector3 Lean(double u,double t,double off)=>V(u,.68+.56*t-off*.64,1.21-.47*t-off*.77);
                void Panel(double u0,double u1,double t0,double t1,double off,int slot)=>p.Loft(new[]{new[]{Lean(u0,t0,0),Lean(u1,t0,0),Lean(u1,t1,0),Lean(u0,t1,0)},new[]{Lean(u0+.025,t0+.03,off),Lean(u1-.025,t0+.03,off),Lean(u1-.025,t1-.03,off),Lean(u0+.025,t1-.03,off)}},slot,0,false,true,Lean(0,0,1)-Lean(0,0,0));
                foreach(int s in Sides){double a=s<0?-1.26:.06,b=s<0?-.06:1.26;Panel(a,b,.36,.94,.022,Shell);Panel(a+.3,b-.3,.1,.27,.018,Armour);Panel(a+.34,b-.34,.13,.24,.026,Warm);}
                foreach(int s in Sides){
                    // Half of a hull frame: it meets its other half on the next panel and follows the lean.
                    Vector3[] Rib(double v,double w)=>new[]{V(s*1.5,v,1.3),V(s*1.33,v,1.3),V(s*1.38,v,w),V(s*1.5,v,w)};
                    p.Loft(new[]{Rib(-1.28,1.155),Rib(-.98,1.155),Rib(-.9,1.17),Rib(.66,1.17),Rib(1.27,.655)},Paint2,.02,false,false);
                    foreach(double v in new[]{-.78,.5})ForgeKit.Disc(p,s*1.445,v,.026,.022,1.18,1.158,Metal,6);
                }
                // Handrail on stand-offs.
                p.Tube(-1.36,-.52,1.165,1.36,-.52,1.165,.02,.02,Metal,8);foreach(double u in new[]{-.9,0,.9})p.Tube(u,-.52,1.165,u,-.52,1.24,.014,.02,Metal,6);
            }
            if(command){
                ForgeKit.Rail(p,Ivory,.02,1.5,(.95,1.29),(1.02,1.2),(1.46,.92),(1.46,1.29));
                foreach(int s in Sides){p.Box(s*1.43,-.08,1.22,.14,2.45,.14,Ivory,.03);foreach(double v in new[]{-1.0,-.2,.6})ForgeKit.Disc(p,s*1.43,v,.03,.025,1.15,1.13,Metal,6);}
            }
            Bulkhead(p,room);
            foreach(double u in new[]{-.75,-.25,.25,.75})p.Box(u,-1.232,1.157,.2,.022,.016,Warm);
            ForgeKit.Rail(p,Paint2,.02,1.5,(-1.3,1.29),(-1.3,1.165),(-1.2,1.165),(-.96,1.29));
        }
        /// <summary>Equipment on an inner wall, chosen by what the room is for.</summary>
        static void Bulkhead(ForgeSheet p,string room){
            if(room=="bridge"||room=="cockpit"){ForgeKit.Pipe(p,V(-1.06,.93,1.17),V(1.06,.93,1.17),.032,Metal,2);ForgeKit.Pipe(p,V(-1.06,.83,1.18),V(1.06,.83,1.18),.022,Radiator,0);}
            switch(room){
                case "engineering":case "reactor":case "hatch":case "garage":
                    p.Box(.5,.22,1.2,.78,.72,.1,Shell,.03);double[] turns={2.3,1.1,.4};
                    for(int i=0;i<3;i++)ForgeKit.Gauge(p,.26+i*.24,.42,1.15,.09,-1,turns[i]);
                    ForgeKit.Switches(p,.5,.12,1.15,7,-1);p.Box(.5,-.08,1.145,.68,.035,.02,Warning);
                    foreach(double x in new[]{-.82,-.62})ForgeKit.Pipe(p,V(x,-1.2,1.18),V(x,.72,1.18),.04,Metal,3);break;
                case "quarters":case "habitat":case "airlock":
                    foreach(double x in new[]{.28,.68}){p.Box(x,.02,1.18,.36,1.3,.12,Shell,.03);ForgeKit.Grille(p,x,.46,1.115,.11,.09,-1,3);p.Box(x+.12,.02,1.11,.025,.16,.025,Metal);p.Box(x,-.32,1.118,.16,.06,.008,Warning);}break;
                case "bridge":case "cockpit":
                    // A wall of displays: one wide plot between two stacks.
                    p.Box(0,.3,1.17,2.3,.92,.1,Armour,.04);
                    p.Box(0,.3,1.115,1.02,.74,.02,DarkGlass);ForgeKit.Readout(p,0,.3,1.1,.46,.33,3);
                    foreach(int s in Sides){for(int i=0;i<2;i++){double y=.49-i*.38;p.Box(s*.83,y,1.115,.5,.34,.02,DarkGlass);ForgeKit.Readout(p,s*.83,y,1.1,.21,.14,5+i*2+s);}}
                    p.Box(0,-.5,1.18,1.5,.18,.1,Armour,.03);ForgeKit.Switches(p,0,-.5,1.13,14,-1);break;
                case "navroom":
                    p.Box(0,.3,1.19,1.6,.62,.1,Armour,.03);
                    for(int i=-1;i<2;i++){double x=i*.48;p.Box(x,.39,1.14,.38,.26,.02,DarkGlass);ForgeKit.Readout(p,x,.39,1.127,.18,.12,(int)((x+.5)*4));ForgeKit.Switches(p,x,.13,1.14,4,-1,Math.Abs((int)(x*2)));}
                    foreach(int s in Sides)ForgeKit.Gauge(p,s*.66,.12,1.14,.07,-1,1.9);break;
                default:
                    ForgeKit.Grille(p,-.52,-.74,1.17,.28,.16,-1);p.Pad(-.46,.3,.42,.3,1.2,1.15,Armour,.08,.03);
                    p.Box(-.46,.34,1.146,.66,.34,.014,DarkGlass);ForgeKit.Readout(p,-.46,.34,1.137,.3,.15,room.Length);ForgeKit.Switches(p,-.46,.08,1.15,6,-1,1);
                    p.Box(.56,.28,1.18,.34,.46,.12,Shell,.03);ForgeKit.Switches(p,.56,.2,1.12,3,-1,0);p.Box(.56,.42,1.118,.2,.08,.008,Warning);break;
            }
        }
        static bool Service(string room)=>room=="corridor"||room=="engineering"||room=="reactor";
        static void Floor(ForgeSheet p,string room){
            p.Inside();p.Box(0,0,1.36,3,3,.12,Shell);if(!p.Close)return;
            bool service=Service(room);double half=service?.41:0,wide=(1.46-half)*.5;
            foreach(int s in Sides)foreach(int t in Sides){
                double x=s*(half+wide);p.Pad(x,t*.74,wide-.012,.725,1.3,1.252,Deck,.05,.012);
                foreach(int k in Sides)p.Box(x+k*.12,t*1.36,1.249,.1,.035,.006,Deck);
                // Countersunk fixings in the plate corners.
                foreach(int k in Sides)foreach(int j in Sides)p.Face(Armour,Vector3.back,ForgeSheet.Octagon(x+k*(wide-.09),t*.74+j*.63,.022,.022,.009,1.2505));
            }
            if(room=="bridge"||room=="cockpit"||room=="station"){p.Pad(0,0,.62,1.47,1.27,1.246,Shell,.03,.008);foreach(int s in Sides)p.Box(s*.57,0,1.245,.02,2.9,.006,Metal);for(int i=0;i<18;i++)p.Box(0,-1.36+i*.16,1.246,1.0,.05,.006,Deck);}
            if(!service)return;
            foreach(int s in Sides){p.Box(s*.39,0,1.262,.04,2.96,.045,Metal);ForgeKit.Pipe(p,V(s*.16,-1.5,1.33),V(s*.16,1.5,1.33),.03,s>0?Radiator:Metal,2);}
            for(int i=0;i<15;i++)p.Box(0,-1.4+i*.2,1.262,.74,.05,.025,Metal);
        }
        static void Ceiling(ForgeSheet p,string room){
            p.Inside();p.Box(0,0,1.4,3,3,.1,Shell);if(!p.Close)return;
            if(room=="bridge"||room=="cockpit"||room=="station"){Coffer(p);return;}
            p.Pad(0,0,1.3,1.3,1.36,1.28,Ivory,.45,.03);
            foreach(int s in Sides){
                p.Box(s*.36,0,1.268,.2,1,.02,Armour);p.Box(s*.36,0,1.252,.09,.9,.012,Warm);for(int i=0;i<4;i++)p.Box(s*.36,-.33+i*.22,1.235,.2,.025,.02,Metal);
            }
            foreach(int s in Sides){
                p.Tube(s*1.22,-1.5,1.24,s*1.22,1.5,1.24,.06,.06,Metal,8,false);
                if(!Service(room)){p.Box(s*.84,0,1.25,.26,3,.07,Shell);continue;}
                foreach(int t in Sides)p.Box(s*.82+t*.13,0,1.27,.025,3,.08,Metal);for(int i=0;i<4;i++)p.Box(s*.82,-1.12+i*.75,1.3,.26,.035,.02,Metal);
                foreach(int t in Sides)p.Tube(s*.82+t*.055,-1.5,1.27,s*.82+t*.055,1.5,1.27,.022,.022,t<0?Armour:Radiator,5,false);
            }
        }
        /// <summary>Command ceiling: a deep cast frame round a lit recess. The two lamps stay where the shader reflects them.</summary>
        static void Coffer(ForgeSheet p){
            Vector3[] Oct(double half,double cut,double w)=>ForgeSheet.Octagon(0,0,half,half,cut,w);var down=Vector3.back;
            p.Loft(new[]{Oct(1.47,.5,1.35),Oct(1.44,.5,1.2),Oct(1.38,.48,1.155),Oct(1.16,.42,1.155),Oct(1.1,.4,1.19)},Ivory,0,false,false,down);
            p.Loft(new[]{Oct(1.1,.4,1.19),Oct(1.0,.37,1.33)},Shell,0,false,false,down);
            // A cove line tucked under the lip, and the dark well it washes.
            p.Loft(new[]{Oct(1.075,.392,1.224),Oct(1.05,.384,1.262)},Warm,0,false,false,down);p.Face(Armour,down,Oct(1.02,.38,1.325));
            foreach(int s in Sides){
                p.Box(s*.36,0,1.3,.24,1.06,.05,Armour);p.Box(s*.36,0,1.27,.09,.9,.012,Warm);for(int i=0;i<7;i++)p.Box(s*.36,-.42+i*.14,1.25,.2,.014,.045,Metal);
                // Ribs step down from the frame to the lamp trays; a duct and its lines run between them.
                for(int i=-2;i<3;i++)p.Loft(new[]{new[]{V(s*.52,i*.3-.03,1.33),V(s*.52,i*.3+.03,1.33),V(s*1.02,i*.3+.03,1.33),V(s*1.02,i*.3-.03,1.33)},new[]{V(s*.54,i*.3-.022,1.29),V(s*.54,i*.3+.022,1.29),V(s*1.0,i*.3+.022,1.22),V(s*1.0,i*.3-.022,1.22)}},Shell);
                p.Tube(s*.13,-1.0,1.285,s*.13,1.0,1.285,.022,.022,s>0?Radiator:Metal,6,false);
                foreach(int t in Sides){ForgeKit.Disc(p,s*1.27,t*.62,.03,.024,1.16,1.138,Metal,6);ForgeKit.Disc(p,s*.62,t*1.27,.03,.024,1.16,1.138,Metal,6);
                    // Speaker or air outlet in each corner of the frame.
                    ForgeKit.Disc(p,s*1.07,t*1.07,.075,.065,1.158,1.142,Armour,12);ForgeKit.Disc(p,s*1.07,t*1.07,.03,.026,1.144,1.134,Metal,8);}
            }
            p.Box(0,0,1.29,.17,1.9,.06,Paint2,.02);for(int i=-1;i<2;i++)p.Box(0,i*.6,1.27,.34,.09,.1,Metal,.02);
        }
        /// <summary>A door leaf. Its foot is on the deck at y = -1.25, so the livery meets the walls beside it.</summary>
        internal static ForgePart Leaf(double wide,double tall){
            var part=new ForgePart("door",0);var p=part.On().Inside();const double foot=-1.25;double half=wide*.5,top=foot+tall,mid=foot+tall*.5;
            p.Box(0,mid,0,wide,tall,.1,Armour);
            if(wide>4){// Shutter: broad pressed courses between posts, hazard paint along the foot.
                int bays=Math.Max(2,(int)Math.Round(wide/2));double pitch=wide/bays;int courses=Math.Max(3,(int)(tall/.55));double rise=(tall-.2)/courses;
                foreach(int s in Sides){
                    for(int b=0;b<bays;b++){double u=-half+(b+.5)*pitch;
                        for(int c=0;c<courses;c++)p.Pad(u,foot+.2+(c+.5)*rise,pitch*.5-.13,rise*.5-.02,s*.05,s*.12,c==courses-2?Shell:Ivory,.07,.035);
                        for(int k=0;k<(int)(pitch/.3);k++)p.Loft(new[]{Slash(u-pitch*.5+.15+k*.3,s*.055),Slash(u-pitch*.5+.15+k*.3,s*.075)},Warning);
                        p.Box(u,foot+.2+(courses-1.5)*rise,s*.125,.5,.05,.02,Warm);}
                    for(int b=0;b<=bays;b++){double u=Math.Max(-half+.09,Math.Min(half-.09,-half+b*pitch));p.Box(u,mid,s*.1,.18,tall,.11,Paint2,.03);for(int c=0;c<3;c++)ForgeKit.Disc(p,u,foot+tall*(.2+.3*c),.035,.03,s*.15,s*.175,Metal,6);}
                }
                return part;
            }
            Vector3[] Slash(double u,double w)=>new[]{V(u,foot+.03,w),V(u+.13,foot+.03,w),V(u+.25,foot+.17,w),V(u+.12,foot+.17,w)};
            foreach(int s in Sides){
                // Stiles and rails stand proud; two pressed panels sit between them.
                foreach(int t in Sides)p.Box(t*(half-.07),mid,s*.075,.14,tall,.08,Paint2,.025);
                foreach(double y in new[]{foot+.09,top-.09})p.Box(0,y,s*.075,wide-.28,.18,.08,Paint2,.025);
                p.Pad(0,-.71,half-.17,.36,s*.05,s*.1,Ivory,.12,.04);p.Pad(0,.42,half-.17,tall*.5-.62,s*.05,s*.1,Ivory,.16,.04);
                // Port: a bolted ring round thick glass.
                p.Pad(0,.5,.27,.2,s*.09,s*.135,Metal,.11,.03);p.Pad(0,.5,.21,.14,s*.13,s*.139,DarkGlass,.08,.004);
                foreach(int t in Sides)foreach(int u in Sides){ForgeKit.Disc(p,t*.2,.5+u*.165,.014,.012,s*.13,s*.145,Armour,6);ForgeKit.Disc(p,t*(half-.07),.1+u*.72,.024,.02,s*.112,s*.13,Metal,6);}
                // Dogs, hand wheel and a status bar.
                foreach(int t in Sides){p.Box(t*(half-.2),-.16,s*.11,.2,.09,.07,Metal,.02);p.Tube(t*(half-.3),-.16,s*.13,0,-.16,s*.13,.014,.014,Metal,6);}
                ForgeKit.Hoop(p,0,-.16,.13,.018,s*.17,Accent,20);ForgeKit.Disc(p,0,-.16,.045,.035,s*.1,s*.185,Armour,12);for(int k=0;k<3;k++){double a=Math.PI*(.5+k*2/3.0);p.Tube(0,-.16,s*.17,Math.Cos(a)*.13,-.16+Math.Sin(a)*.13,s*.17,.011,.011,Metal,6);}
                p.Box(0,top-.09,s*.118,.3,.03,.008,Warm);
                for(int k=0;k<(int)((wide-.3)/.28);k++)p.Loft(new[]{Slash(-half+.14+k*.28,s*.114),Slash(-half+.14+k*.28,s*.118)},Warning);
            }
            return part;
        }
        static void Doorway(ForgeSheet p){
            p.Inside();
            foreach(int s in Sides){
                p.Box(s*1.08,-.1,1.41,.56,2.5,.18,Shell,.04);if(!p.Close)continue;
                p.Box(s*.82,.55,1.34,.05,.7,.06,Warm);p.Pad(s*1.09,-.02,.1,.17,1.33,1.295,Armour,.03,.01);p.Box(s*1.09,.07,1.292,.12,.07,.006,DarkGlass);p.Box(s*1.09,.07,1.288,.08,.012,.004,Warm);foreach(double v in new[]{-.05,-.11})p.Tube(s*1.09,v,1.3,s*1.09,v,1.283,.018,.016,v<-.1?Warning:Ivory,8);
                // A gusset turns the square head of the opening into a shoulder.
                Vector3[] Gusset(double w)=>new[]{V(s*.82,.93,w),V(s*.56,.93,w),V(s*.82,.62,w)};p.Loft(new[]{Gusset(1.35),Gusset(1.47)},Shell,.02);
                foreach(double v in new[]{-.35,.05,.95})ForgeKit.Disc(p,s*1.18,v,.03,.025,1.325,1.305,Metal,6);
            }
            p.Box(0,1.13,1.41,1.62,.44,.18,Shell,.04);p.Box(0,-1.262,1.41,1.62,.05,.2,Armour);
            foreach(double w in new[]{1.33,1.49})p.Box(0,-1.232,w,1.56,.012,.025,Warning);
            if(p.Close)for(int i=0;i<11;i++)p.Box(-.7+i*.14,-1.232,1.41,.05,.012,.11,Metal);
        }
        static void HatchFrame(ForgeSheet p){
            foreach(int s in Sides){p.Box(s*1.35,0,1.4,.3,3,.26,Paint,.04);if(p.Close)p.Box(s*1.19,-.1,1.38,.04,2.3,.28,Warning);}
            p.Box(0,1.27,1.405,2.4,.44,.27,Paint,.04);p.Box(0,-1.38,1.38,2.4,.24,.24,Armour,.02);if(p.Close)p.Box(0,1.09,1.52,1.5,.06,.04,Lamp);
        }
        static void BayMouth(ForgeSheet p){
            p.Box(0,1.52,1.4,3,.2,.2,Paint,.04);p.Box(0,-1.37,1.75,3,.22,.5,Armour,.02);p.Box(0,-1.255,1.9,3,.02,.16,Warning);if(p.Close)p.Box(0,1.4,1.44,2.6,.05,.06,Lamp);
        }
        /// <summary>A chamfered pier across the corner of two walls, at +X +Z. It is what stops a room reading as a box.</summary>
        internal static void Corner(ForgePart part){
            if(!part.close)return;var p=part.On().Inside();
            Vector3[] Plan(double y,double grow)=>new[]{V(1.3,y,.74-grow),V(1.14,y,.74-grow),V(.74-grow,y,1.14),V(.74-grow,y,1.3),V(1.3,y,1.3)};
            p.Loft(new[]{Plan(-1.25,.1),Plan(-1.0,.1),Plan(-.9,0),Plan(.8,0),Plan(1.27,.24)},Ivory,.02,false,false);
            // A light slot and kick plate down its face.
            Vector3 In(double along,double y,double off){double k=Math.Sqrt(.5);return V(.94+along*k-off*k,y,.94-along*k-off*k);}
            void Strip(double y0,double y1,double half,double off,int slot){p.Loft(new[]{new[]{In(-half,y0,off-.03),In(half,y0,off-.03),In(half,y0,off),In(-half,y0,off)},new[]{In(-half,y1,off-.03),In(half,y1,off-.03),In(half,y1,off),In(-half,y1,off)}},slot);}
            Strip(-.7,.62,.1,.014,Armour);Strip(-.62,.54,.028,.024,Warm);Strip(-1.22,-1.04,.27,.09,Paint2);
            foreach(double y in new[]{-.8,.72})foreach(int s in Sides)p.Tube(In(s*.17,y,-.02),In(s*.17,y,.012),.022,.018,Metal,6);
        }

        static void Crate(ForgeSheet p,double x,double z,double size,int slot=Paint2,double lift=0){
            double y=-1.28+lift+size*.5;p.Box(x,y,z,size,size,size,slot,.04);p.Box(x,y,z,size*1.04,size*.16,size*1.04,Warning);
            foreach(int s in Sides)foreach(int t in Sides)p.Box(x+s*size*.46,y,z+t*size*.46,size*.14,size*1.03,size*.14,Armour);
        }
        static void Furniture(ForgeSheet p,string room){
            const double f=-1.26;
            switch(room){
                case "cockpit":Pilot(p,f);break;
                case "bridge":foreach(int s in Sides){
                    // A faired column that leans up to its slate.
                    Vector3[] Trunk(double y,double w,double d,double z)=>new[]{V(s-w,y,z-d*.6),V(s-w*.6,y,z-d),V(s+w*.6,y,z-d),V(s+w,y,z-d*.6),V(s+w,y,z+d*.7),V(s-w,y,z+d*.7)};
                    p.Loft(new[]{Trunk(f,.2,.2,-1),Trunk(f+.1,.19,.18,-1),Trunk(f+.4,.13,.13,-1.02),Trunk(f+.9,.17,.15,-1)},Paint2,.02);p.Loft(new[]{Trunk(f,.215,.215,-1),Trunk(f+.05,.215,.215,-1)},Armour,.01);p.Box(s,f+.45,-.92,.14,.4,.02,Shell);p.Box(s,f+.62,-.905,.1,.012,.01,Warm);
                    Vector3[] Top(double y,double half,double z0,double z1,double lift)=>new[]{V(s-half,y+lift,z0),V(s+half,y+lift,z0),V(s+half,y,z1),V(s-half,y,z1)};
                    p.Loft(new[]{Top(f+.86,.17,-1.16,-.82,.12),Top(f+.93,.19,-1.18,-.8,.12)},Paint2,.02);p.Loft(new[]{Top(f+.932,.13,-1.1,-.86,.085),Top(f+.94,.13,-1.1,-.86,.085)},DarkGlass);
                    for(int i=0;i<4;i++)p.Box(s-.09+i*.06,f+.945,-.835,.028,.012,.022,i%2!=0?Warm:Lamp);}break;
                case "station":Station(p,f);break;
                case "habitat":
                    p.Tube(-1,f+.32,-.98,-1,f+.4,-.98,.24,.24,Paint2,12);p.Tube(-1,f,-.98,-1,f+.32,-.98,.05,.05,Metal,8);p.Tube(-1,f,-.98,-1,f+.04,-.98,.2,.16,Armour,10);
                    p.Box(1.02,f+.35,1.02,.4,.7,.4,Paint2,.04);p.Box(1.02,f+.76,1.02,.3,.12,.3,Warm);break;
                case "quarters":
                    foreach(double y in new[]{.35,1.45}){
                        p.Box(-.98,f+y,0,.5,.14,2,Metal,.03);p.Box(-.98,f+y+.12,0,.46,.1,1.9,Accent,.04);p.Box(-.98,f+y+.2,.74,.36,.1,.34,Paint,.04);
                        p.Box(-.75,f+y+.17,-.2,.03,.2,1.1,Metal);p.Box(-1.18,f+y+.45,.7,.04,.05,.3,Warm);
                    }
                    p.Box(1.06,f+.9,-1.02,.36,1.8,.36,Paint2,.04);break;
                case "engineering":foreach(var (x,z) in new[]{(-1,-1),(1,-1),(1,1)}){
                    p.Box(x*1.02,f+.75,z*1.02,.4,1.5,.4,Paint2,.04);p.Box(x*.8,f+1.1,z*1.02,.04,.3,.26,Lamp);p.Tube(x*1.02,f+1.5,z*1.02,x*1.02,1.3,z*1.02,.08,.08,Metal,8);
                    for(int i=0;i<4;i++)p.Box(x*.815,f+.3+i*.1,z*1.02,.02,.04,.28,Armour);}break;
                case "reactor":
                    p.Tube(0,f,0,0,f+.28,0,.66,.5,Armour,12);p.Tube(0,f+.28,0,0,1.04,0,.24,.24,Warm,12,false);
                    for(int i=0;i<5;i++){double y=f+.42+i*.42;p.Tube(0,y,0,0,y+.12,0,.42,.42,Metal,12);for(int k=0;k<4;k++){double a=Math.PI*.5*k;p.Box(Math.Cos(a)*.42,y+.06,Math.Sin(a)*.42,.1,.16,.1,Paint2);}}
                    p.Tube(0,1.04,0,0,1.34,0,.5,.66,Armour,12);
                    for(int i=0;i<4;i++){double a=Math.PI*.5*(i+.5);p.Tube(Math.Cos(a)*.48,f,Math.Sin(a)*.48,Math.Cos(a)*.48,1.2,Math.Sin(a)*.48,.05,.05,Warning,8,false);}break;
                case "cargo":Crate(p,-.95,-.95,.62);Crate(p,-.95,-.95,.44,Paint,.62);Crate(p,.98,.98,.56);break;
                case "airlock":foreach(int s in Sides){p.Box(s*1.04,f+.9,-1.04,.32,1.8,.32,Warning,.04);p.Box(s*1.04,f+1.2,1.04,.3,.5,.3,Paint,.04);}break;
                case "shaft":foreach(int s in Sides)p.Tube(s*.32,-1.5,-1.08,s*.32,1.5,-1.08,.05,.05,Warning,8,false);for(int i=0;i<9;i++)p.Tube(-.32,-1.35+i*.34,-1.08,.32,-1.35+i*.34,-1.08,.035,.035,Metal,6,false);break;
                case "corridor":foreach(int s in Sides){p.Tube(s*1.14,f,-1.14,s*1.14,f+.26,-1.14,.08,.055,Paint2,8);p.Tube(s*1.14,f+.26,-1.14,s*1.14,f+.285,-1.14,.042,.042,Warm,8);}break;
            }
        }
        static void Pilot(ForgeSheet p,double f){
            p.Box(0,f+.22,-.1,.34,.44,.34,Metal,.03);
            Vector3[] Back(double h,double z,double w,double d)=>new[]{V(-w,f+h,z),V(-w*.62,f+h,z-d),V(w*.62,f+h,z-d),V(w,f+h,z),V(w*.72,f+h,z+.07),V(-w*.72,f+h,z+.07)};
            p.Loft(new[]{Back(.5,-.36,.34,.06),Back(.78,-.45,.3,.1),Back(1.12,-.51,.36,.11),Back(1.38,-.54,.25,.08),Back(1.52,-.53,.14,.05)},Paint2,.03);
            Vector3[] Pan(double z,double w,double h,double t)=>new[]{V(-w,f+h,z),V(w,f+h,z),V(w*.9,f+h+t,z),V(-w*.9,f+h+t,z)};
            p.Loft(new[]{Pan(-.42,.33,.47,.11),Pan(-.05,.35,.45,.11),Pan(.2,.29,.47,.07)},Paint2,.03);
            foreach(int s in Sides){
                p.Tube(s*.25,f+.62,-.38,s*.27,f+1.2,-.46,.065,.05,Ivory,8);p.Tube(s*.3,f+.62,-.42,s*.34,f+.68,.12,.04,.035,Metal,8);p.Box(s*.1,f+1.02,-.405,.045,.62,.02,Warning);
                p.Tube(s*.17,f+.56,-.46,s*.2,f+1.1,-.635,.028,.028,Metal,8);p.Tube(s*.2,f+1.1,-.635,s*.11,f+1.43,-.625,.028,.02,Metal,8);
            }
            // Horizontal quilting on the seat, and what the crew behind sees of it.
            for(int i=0;i<4;i++)p.Box(0,f+.72+i*.15,-.375-i*.018,.36,.105,.035,Ivory);
            p.Box(0,f+1.36,-.45,.26,.14,.09,Armour,.03);p.Box(0,f+.98,-.632,.34,.09,.02,Accent);p.Box(0,f+.84,-.6,.2,.14,.035,Armour);p.Box(0,f+1.37,-.64,.12,.03,.012,Warm);
            // A light ring let into the deck round the seat.
            void Halo(int slot,double r0,double r1,double y){Vector3[] Ring(double r)=>System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Select(System.Linq.Enumerable.Range(0,40),i=>V(Math.Cos(Math.PI*i/20)*r,f+y,-.1+Math.Sin(Math.PI*i/20)*r)));p.Loft(new[]{Ring(r0),Ring(r1)},slot,0,false,false,Vector3.up);}
            Halo(Armour,1.04,1.18,.03);Halo(Warm,1.095,1.125,.034);
            p.Box(0,1.2,.42,1.12,.1,.66,Armour,.04);p.Box(0,1.14,.42,.98,.03,.54,Shell);
            for(int row=0;row<4;row++)for(int i=0;i<9;i++){double x=-.4+i*.1,z=.24+row*.12;p.Tube(x,1.125,z,x,1.112,z,.018,.015,Metal,6);p.Tube(x,1.115,z,x,1.085,z+((i+row)%3==0?.02:-.02),.007,.01,Ivory,5);if((i+row*2)%4==0)p.Box(x,1.122,z+.048,.03,.008,.02,row%2!=0?Warm:Warning);}
            foreach(int s in Sides){p.Box(s*.47,1.12,.42,.025,.014,.5,Lamp);p.Tube(s*.42,1.24,.42,s*.42,1.46,.42,.03,.03,Metal,6);}
            const double lift=PlanetSpacecraft.PanelLift;double d=f+lift;
            void Slab(double x0,double x1,double z0,double z1,double d0,double d1){
                Vector3[] End(double x,double z,double e)=>new[]{V(x,d+.5-e*.2,z-.19),V(x,d+.73-e,z-.17),V(x,d+.77-e,z-.1),V(x,d+.7-e,z+.2),V(x,d+.48-e*.2,z+.2)};
                p.Loft(new[]{End(x0,z0,d0),End(x1,z1,d1)},Paint2,.025);
            }
            Slab(-.52,.52,.92,.92,0,0);
            foreach(int s in Sides){
                Slab(s*.53,s*.95,.91,.72,0,.06);p.Tube(s*.53,d+.735,.745,s*.94,d+.675,.555,.028,.028,Armour,8);p.Tube(s*.36,f,.96,s*.46,d+.42,.92,.09,.12,Armour,8);
                for(int i=0;i<6;i++){double t=i/5.0;p.Box(s*(.62+.24*t),d+.755-.045*t,.84-.11*t,.045,.018,.045,i%3==0?Warm:Metal);}
            }
            p.Tube(-.52,d+.745,.745,.52,d+.745,.745,.03,.03,Armour,8);p.Tube(0,f,.5,0,f+.52,.42,.045,.03,Metal,8);p.Tube(-.1,f+.55,.41,.1,f+.55,.41,.034,.034,Armour,10);p.Box(0,f+.57,.395,.11,.075,.05,Paint2,.01);p.Box(0,f+.575,.366,.05,.03,.008,Warm);
            foreach(int s in Sides){
                p.Tube(s*.1,f+.55,.41,s*.17,f+.57,.4,.03,.026,Armour,8);p.Tube(s*.17,f+.57,.4,s*.185,f+.67,.385,.028,.024,Armour,8);p.Tube(s*.185,f+.67,.385,s*.17,f+.71,.385,.024,.018,Armour,8);p.Tube(s*.183,f+.69,.365,s*.183,f+.69,.355,.01,.01,Warning,6);double dx=s*.045;
                p.Tube(-.52+dx,f+.75,.22,-.52+dx,f+.88,.325,.011,.009,Metal,8);p.Tube(-.52+dx,f+.865,.313,-.52+dx,f+.915,.353,.016,.024,s<0?Accent:Armour,12);p.Tube(-.52+dx,f+.915,.353,-.52+dx,f+.925,.361,.024,.014,s<0?Accent:Armour,12);p.Box(-.52+dx,f+.753,.22,.02,.006,.2,Armour);
            }
            for(int i=-1;i<2;i++)p.Box(i*.5,d+.86,.92,.42,.2,.04,DarkGlass);
            foreach(int s in Sides){p.Box(s*.52,f+.7,.2,.18,.1,.7,Paint2,.02);for(int i=0;i<5;i++){p.Tube(s*.53,f+.75,-.04+i*.12,s*.53,f+.758,-.04+i*.12,.034,.034,Armour,12);p.Tube(s*.53,f+.755,-.04+i*.12,s*.53,f+.785,-.04+i*.12,.024,.02,Metal,10);p.Box(s*.53,f+.786,-.03+i*.12,.005,.003,.02,Ivory);p.Box(s*.46,f+.755,-.04+i*.12,.022,.012,.03,i%2!=0?Warm:Warning);}}
            double[] turns={2.4,1.6,.9,.3};for(int i=0;i<4;i++)ForgeKit.Gauge(p,-.36+i*.24,d+.62,.715,.075,-1,turns[i]);ForgeKit.Switches(p,0,d+.4,.72,11,-1);
        }
        static void Station(ForgeSheet p,double f){
            Vector3[] Side(double x)=>new[]{V(x,f,.98),V(x,f+.12,1),V(x,f+.72,.72),V(x,f+.73,1.12),V(x,f,1.15)};p.Loft(new[]{Side(-.92),Side(.92)},Shell,.02);p.Box(0,f+.09,.985,1.7,.1,.03,Armour);
            foreach(int s in Sides){p.Box(s*.94,f+.38,1,.07,.76,.34,Ivory);ForgeKit.Gauge(p,s*.62,f+.46,.845,.085,-1,1.2+s);}
            ForgeKit.Switches(p,0,f+.42,.85,9,-1);ForgeKit.Switches(p,0,f+.24,.93,7,-1,0);
            Vector3[] Desk(double x,double z0,double z1,double y0,double y1)=>new[]{V(x,y0-.07,z0),V(x,y1-.07,z1),V(x,y1,z1),V(x,y0,z0)};
            p.Loft(new[]{Desk(-.92,.68,1,f+.72,f+.8),Desk(.92,.68,1,f+.72,f+.8)},Paint2,.02);p.Loft(new[]{Desk(-.6,.74,.92,f+.735,f+.78),Desk(.6,.74,.92,f+.735,f+.78)},DarkGlass);
            for(int i=0;i<9;i++)p.Box(-.48+i*.12,f+.765,.8,.06,.014,.045,i%3==0?Warm:Metal);
            Vector3 up=V(0,.87,.49),back=V(0,-.49,.87);
            Vector3[] Bezel(double depth,double grow){var c=V(0,-.22,.98)+back*(float)depth;Vector3 Q(int x,int y)=>c+V(x*(.54+grow),0,0)+up*(float)(y*(.26+grow));return new[]{Q(-1,-1),Q(1,-1),Q(1,1),Q(-1,1)};}
            p.Loft(new[]{Bezel(.015,0),Bezel(.07,.045)},Armour,.01);
            foreach(int s in Sides){p.Tube(s*.83,f+.78,.9,s*.83,f+.93,.9,.035,.035,Metal,6);p.Tube(s*.83,f+.93,.9,s*.83,f+.97,.9,.06,.05,s<0?Warning:Lamp,8);}
        }

        // ---------------------------------------------------------------- conduit, switch, navigation table
        const double Run=-1.238,Riser=1.06;
        internal static void Conduit(ForgePart part,bool live){
            void Lay(ForgeSheet p,Vector3 a,Vector3 b){
                var mid=(a+b)*.5f;var along=(b-a).normalized;
                if(live){var lift=Mathf.Abs(a.y-b.y)<.01f?V(0,.034,0):V(-.03,0,-.03);p.Tube(mid-along*.035f+lift,mid+along*.035f+lift,.014,.014,Warm,4);}
                else{p.Tube(a,b,.024,.024,Armour,6,false);p.Tube(mid-along*.07f,mid+along*.07f,.036,.036,Metal,6);}
            }
            var hub=part.On().Inside();if(live)hub.Box(0,Run+.036,0,.05,.012,.05,Warm);else hub.Box(0,Run,0,.14,.06,.14,Paint2);
            foreach(var (face,x,y,z) in new[]{("+x",1,0,0),("-x",-1,0,0),("+y",0,1,0),("-y",0,-1,0),("+z",0,0,1),("-z",0,0,-1)}){
                var p=part.On(ForgeShow.Linked,face).Inside();var centre=V(0,Run,0);
                if(y==0){Lay(p,centre,V(x*1.5,Run,z*1.5));continue;}
                var corner=V(Riser,Run,Riser);Lay(p,centre,corner);Lay(p,corner,V(Riser,y*1.5,Riser));
            }
        }
        internal static void Breaker(ForgeSheet p){
            p.Inside();p.Box(0,Run+.12,0,.62,.34,.62,Paint2,.04);p.Box(0,Run+.34,0,.36,.1,.36,Warning,.03);p.Tube(0,Run+.36,0,.14,Run+.72,0,.05,.05,Metal,8);p.Tube(.14,Run+.72,0,.17,Run+.8,0,.09,.09,Warning,8);
        }
        /// <summary>Origin is the glass of the table; the deck is a metre below.</summary>
        internal static void Table(ForgeSheet p){
            p.Inside();int n=p.Close?48:16;
            void Lathe(int slot,params (double r,double y)[] profile){
                p.Loft(Array.ConvertAll(profile,q=>{var ring=new Vector3[n];for(int i=0;i<n;i++){double a=Math.PI*2*i/n;ring[i]=V(Math.Cos(a)*q.r,q.y,Math.Sin(a)*q.r);}return ring;}),slot,0,false,false);
            }
            Lathe(Armour,(.5,-1),(.47,-.93),(.27,-.86),(.19,-.62),(.2,-.4),(.34,-.24));Lathe(Paint2,(.34,-.24),(.58,-.17),(.69,-.085),(.7,-.035));Lathe(Metal,(.7,-.035),(.685,.004),(.625,.006),(.615,-.035));
            var glass=new Vector3[n];for(int i=0;i<n;i++){double a=Math.PI*2*i/n;glass[i]=V(Math.Cos(a)*.615,-.035,Math.Sin(a)*.615);}p.Face(Armour,Vector3.up,glass);
            Lathe(Lamp,(.205,-.55),(.215,-.53),(.215,-.49),(.205,-.47));Lathe(Warm,(.595,-.172),(.63,-.152),(.648,-.136));if(!p.Close)return;
            for(int i=0;i<8;i++){double a=Math.PI*2*(i+.5)/8,c=Math.Cos(a),s=Math.Sin(a);p.Tube(c*.5,-.985,s*.5,c*.23,-.7,s*.23,.028,.028,Metal,6);p.Tube(c*.2,-.42,s*.2,c*.57,-.2,s*.57,.024,.024,Metal,6);}
            for(int i=0;i<24;i++){double a=Math.PI*2*i/24;p.Tube(Math.Cos(a)*.66,.004,Math.Sin(a)*.66,Math.Cos(a)*.66,.016,Math.Sin(a)*.66,.012,.012,i%6==0?Warm:Armour,6);}
        }
    }
}
