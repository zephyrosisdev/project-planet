using UnityEngine;
using K=MassiveArmy.Planetary.SettlementModuleKind;

namespace MassiveArmy.Planetary
{
    internal static class SettlementDistrictModuleMeshes
    {
        internal static void Draw(ModularGeometry geometry,SettlementDesignModule module,Vector3 size,Quaternion rotation)
        {
            var tint=module.colour;
            var metal=Color.Lerp(tint,new Color(.16f,.20f,.23f),.77f);
            var light=Color.Lerp(tint,Color.white,.48f);
            var glass=new Color(.29f,.60f,.65f);
            Vector3 Point(float x,float y,float z)=>module.position+rotation*Vector3.Scale(size,new Vector3(x,y,z));
            void Box(float x,float y,float z,float w,float h,float d,Color col,Quaternion? tilt=null)
            {
                geometry.Box(Point(x,y,z),Vector3.Scale(size,new Vector3(w,h,d)),col,rotation*(tilt??Quaternion.identity));
            }
            void Beam(Vector3 from,Vector3 to,float width,Color colour)
            {
                var a=Point(from.x,from.y,from.z);
                var b=Point(to.x,to.y,to.z);
                geometry.Box((a+b)*.5f,new Vector3(width,(b-a).magnitude,width),colour,Quaternion.FromToRotation(Vector3.up,b-a));
            }
            void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Color colour)
            {
                geometry.Quad(Point(a.x,a.y,a.z),Point(b.x,b.y,b.z),Point(c.x,c.y,c.z),Point(d.x,d.y,d.z),colour);
            }
            void Ring(float y0,float r0,float y1,float r1,Color colour)
            {
                const int faces=12;
                for(int i=0;i<faces;i++)
                {
                    float a=i*Mathf.PI*2/faces,b=(i+1)*Mathf.PI*2/faces;
                    var p=new Vector3(Mathf.Cos(a),0,Mathf.Sin(a));
                    var q=new Vector3(Mathf.Cos(b),0,Mathf.Sin(b));
                    Quad(p*r0+Vector3.up*y0,p*r1+Vector3.up*y1,q*r1+Vector3.up*y1,q*r0+Vector3.up*y0,colour);
                }
            }
            void Supports(float left,float right,float front,float height)
            {
                for(int side=-1;side<=1;side+=2)
                    Box(side*left,-.5f+height*.5f,front,right,height,right,tint);
            }
            void Glazing(float width,float height)
            {
                Box(0,0,0,width,height,.60f,metal);
                for(int i=-1;i<=1;i++)
                    Box(i*width*.325f,0,.34f,width*.30f,height*.88f,.12f,glass);
            }
            void Gable(float bottom,float top)
            {
                var lb=new Vector3(-.5f,bottom,-.5f);var lf=new Vector3(-.5f,bottom,.5f);
                var rb=new Vector3(.5f,bottom,-.5f);var rf=new Vector3(.5f,bottom,.5f);
                var back=new Vector3(0,top,-.5f);var front=new Vector3(0,top,.5f);
                Quad(lf,front,back,lb,metal); Quad(rb,back,front,rf,metal);
                geometry.Triangle(Point(-.5f,bottom,.5f),Point(.5f,bottom,.5f),Point(0,top,.5f),tint);
                geometry.Triangle(Point(-.5f,bottom,-.5f),Point(0,top,-.5f),Point(.5f,bottom,-.5f),tint);
            }

            switch(module.kind)
            {
                case K.Porch:
                    Box(0,-.47f,.02f,1,.06f,.91f,metal);
                    Supports(.43f,.09f,.34f,.80f);
                    Box(0,.30f,.05f,1,.08f,.98f,tint);
                    Gable(.34f,.49f);
                    break;
                case K.WindowShutters:
                    Box(0,-.46f,.26f,1,.08f,.52f,light);
                    for(int side=-1;side<=1;side+=2)
                    {
                        Box(side*.40f,0,.06f,.18f,.88f,.64f,tint);
                        for(int row=-2;row<=2;row++)Box(side*.40f,row*.16f,.43f,.16f,.065f,.10f,metal);
                    }
                    break;
                case K.BayRoof:
                    Glazing(.86f,.49f);
                    Box(0,-.31f,0,.90f,.12f,.85f,tint);
                    Gable(.23f,.49f);
                    break;
                case K.GardenGate:
                    Supports(.456f,.075f,.03f,.95f);
                    for(int side=-1;side<=1;side+=2)
                    {
                        for(int i=0;i<5;i++)Box(side*(.06f+i*.075f),-.025f,.02f,.045f,.76f,.28f,tint);
                        Box(side*.21f,.20f,.04f,.38f,.085f,.35f,metal);
                        Box(side*.21f,-.29f,.04f,.38f,.085f,.35f,metal);
                    }
                    break;
                case K.Storefront:
                    Glazing(.98f,.90f);
                    Box(0,.45f,.25f,1,.10f,.70f,tint);
                    Box(0,-.39f,.33f,.93f,.10f,.18f,metal);
                    break;
                case K.Marquee:
                    Box(0,-.13f,.04f,1,.35f,.91f,metal);
                    Box(0,.16f,.32f,.96f,.49f,.29f,tint);
                    Box(0,.17f,.484f,.82f,.27f,.035f,light);
                    for(int i=-4;i<=4;i++)Box(i*.097f,-.327f,.34f,.045f,.035f,.10f,light);
                    break;
                case K.MarketKiosk:
                    Supports(.43f,.092f,.38f,.92f); Supports(.43f,.092f,-.38f,.92f);
                    Box(0,-.38f,-.26f,.90f,.24f,.46f,tint);
                    Box(0,-.03f,.29f,.96f,.10f,.30f,light);
                    for(int i=0;i<7;i++)
                        Box((i-3)*.142f,.42f,.02f,.143f,.13f,.99f,i%2==0?tint:metal);
                    break;
                case K.TerraceSeating:
                    for(int side=-1;side<=1;side+=2)
                    {
                        Box(side*.26f,-.03f,0,.39f,.09f,.58f,tint);
                        Box(side*.26f,-.27f,0,.044f,.45f,.085f,metal);
                        for(int end=-1;end<=1;end+=2)
                        {
                            Box(side*.26f,-.26f,end*.40f,.35f,.10f,.16f,light);
                            Box(side*.26f,-.40f,end*.40f,.22f,.20f,.060f,metal);
                        }
                    }
                    break;
                case K.RollerDoor:
                    Box(0,0,0,1,1,.60f,metal);
                    for(int i=0;i<10;i++)Box(0,(i-4.5f)*.087f,.33f,.88f,.065f,.17f,i%2==0?tint:light);
                    Box(0,.44f,.34f,.95f,.10f,.29f,metal);
                    break;
                case K.Gantry:
                    Supports(.44f,.08f,.32f,.89f); Supports(.44f,.08f,-.32f,.89f);
                    for(int side=-1;side<=1;side+=2)
                        Beam(new Vector3(side*.44f,-.36f,.32f),new Vector3(side*.44f,.32f,-.32f),size.x*.021f,metal);
                    Box(0,.42f,0,1,.14f,.76f,tint);
                    Box(.12f,.31f,0,.27f,.16f,.34f,metal);
                    Beam(new Vector3(.12f,.29f,0),new Vector3(.12f,.00f,0),size.x*.009f,light);
                    Box(.12f,-.04f,.02f,.064f,.087f,.09f,tint);
                    break;
                case K.Conveyor:
                    for(int side=-1;side<=1;side+=2)
                        Box(side*.36f,-.25f,0,.065f,.50f,.91f,tint);
                    Box(0,.00f,0,1,.16f,1,metal);
                    for(int i=-5;i<=5;i++)Box(i*.084f,.12f,0,.051f,.09f,.83f,tint);
                    break;
                case K.ExhaustBank:
                    Box(0,-.37f,0,1,.25f,1,metal);
                    for(int i=-1;i<=1;i++)
                    {
                        Box(i*.30f,.02f,0,.20f,.66f,.56f,tint);
                        Box(i*.30f,.31f,.13f,.25f,.17f,.77f,metal);
                    }
                    break;
                case K.BarnDoors:
                    Box(0,0,0,1,1,.42f,metal);
                    for(int side=-1;side<=1;side+=2)
                    {
                        Box(side*.25f,0,.26f,.45f,.89f,.20f,tint);
                        Beam(new Vector3(side*.07f,-.42f,.46f),new Vector3(side*.46f,.42f,.46f),size.x*.042f,light);
                        Box(side*.08f,.02f,.46f,.039f,.084f,.16f,metal);
                    }
                    break;
                case K.Polytunnel:
                    for(int i=0;i<8;i++)
                    {
                        float a=i*Mathf.PI/8,b=(i+1)*Mathf.PI/8;
                        float ax=Mathf.Cos(a)*.5f, ay=Mathf.Sin(a)*.96f-.48f;
                        float bx=Mathf.Cos(b)*.5f, by=Mathf.Sin(b)*.96f-.48f;
                        Quad(new Vector3(ax,ay,-.5f),new Vector3(bx,by,-.5f),new Vector3(bx,by,.5f),new Vector3(ax,ay,.5f),Color.Lerp(glass,light,.40f));
                        for(int z=-1;z<=1;z++)
                            Beam(new Vector3(ax,ay,z*.49f),new Vector3(bx,by,z*.49f),size.x*.018f,tint);
                    }
                    break;
                case K.IrrigationRack:
                    Supports(.4f,.081f,.34f,.72f); Supports(.4f,.081f,-.34f,.72f);
                    for(int i=-1;i<=1;i++)
                    {
                        Box(0,.22f,i*.31f,.97f,.10f,.10f,metal);
                        Box(.32f,.09f,i*.31f,.15f,.22f,.14f,tint);
                    }
                    Box(-.38f,.35f,0,.17f,.16f,1,light);
                    break;
                case K.FeedTrough:
                    Box(0,-.32f,0,.97f,.26f,.80f,metal);
                    for(int side=-1;side<=1;side+=2)
                    {
                        Box(0,.04f,side*.32f,1,.64f,.15f,tint,Quaternion.Euler(side*18,0,0));
                        Box(side*.465f,.03f,0,.07f,.66f,.84f,tint);
                    }
                    Box(0,-.13f,0,.87f,.12f,.60f,light);
                    break;
                case K.Pumpjack:
                    Box(0,-.45f,0,1,.10f,.90f,metal);
                    for(int side=-1;side<=1;side+=2)
                        Beam(new Vector3(side*.29f,-.45f,0),new Vector3(-.12f,.14f,0),size.x*.042f,tint);
                    Beam(new Vector3(-.41f,.14f,0),new Vector3(.38f,.34f,0),size.x*.052f,metal);
                    Box(.37f,.26f,0,.24f,.31f,.37f,tint,Quaternion.Euler(0,0,-24));
                    Beam(new Vector3(.39f,-.43f,0),new Vector3(.39f,.26f,0),size.x*.018f,light);
                    Box(-.31f,-.25f,0,.21f,.28f,.39f,light);
                    break;
                case K.ValveSkid:
                    Box(0,-.44f,0,1,.12f,1,metal);
                    for(int i=-1;i<=1;i++)
                    {
                        Box(i*.28f,-.03f,0,.125f,.62f,.17f,tint);
                        Box(i*.28f,.31f,0,.21f,.09f,.33f,light);
                    }
                    Box(0,-.12f,0,.91f,.22f,.19f,tint);
                    break;
                case K.StorageSphere:
                    Supports(.28f,.068f,.21f,.55f); Supports(.28f,.068f,-.21f,.55f);
                    for(int i=0;i<8;i++)
                    {
                        float a=i*Mathf.PI/8,b=(i+1)*Mathf.PI/8;
                        Ring(.14f-.36f*Mathf.Cos(a),.49f*Mathf.Sin(a),.14f-.36f*Mathf.Cos(b),.49f*Mathf.Sin(b),i==4?light:tint);
                    }
                    break;
                case K.FlareStack:
                    Ring(-.5f,.47f,-.39f,.40f,metal);
                    Ring(-.39f,.18f,.43f,.13f,tint);
                    Ring(.43f,.13f,.5f,.25f,metal);
                    for(int i=0;i<6;i++)Box(0,-.31f+i*.112f,.25f,.36f,.025f,.045f,light);
                    break;
                case K.ClockTower:
                    Box(0,-.17f,0,.72f,.65f,.72f,tint);
                    Box(0,.18f,0,.92f,.22f,.89f,light);
                    for(int side=-1;side<=1;side+=2)
                    {
                        Box(0,.18f,side*.45f,.37f,.17f,.060f,metal);
                        Box(side*.025f,.19f,side*.49f,.047f,.11f,.035f,light,Quaternion.Euler(0,0,-28));
                        Box(side*.083f,.17f,side*.49f,.13f,.028f,.035f,light);
                    }
                    Gable(.32f,.49f);
                    break;
                case K.Colonnade:
                    for(int i=-1;i<=1;i+=2)
                        for(int z=-1;z<=1;z+=2)
                        {
                            Box(i*.41f,-.045f,z*.35f,.105f,.82f,.18f,tint);
                            Box(i*.41f,-.44f,z*.35f,.17f,.11f,.24f,light);
                            Box(i*.41f,.35f,z*.35f,.17f,.09f,.24f,light);
                        }
                    Box(0,.45f,0,1,.10f,1,metal);
                    break;
                case K.Monument:
                    Box(0,-.42f,0,1,.16f,1,metal);
                    Box(0,-.30f,0,.80f,.08f,.80f,light);
                    Ring(-.26f,.29f,.42f,.14f,tint);
                    Ring(.42f,.14f,.5f,0,light);
                    break;
                case K.AccessibleRamp:
                    var frontLeft=new Vector3(-.46f,-.38f,.5f);
                    var frontRight=new Vector3(.46f,-.38f,.5f);
                    var backLeft=new Vector3(-.46f,.42f,-.5f);
                    var backRight=new Vector3(.46f,.42f,-.5f);
                    Quad(frontLeft,frontRight,backRight,backLeft,tint);
                    Quad(new Vector3(-.46f,-.5f,.5f),frontLeft,backLeft,new Vector3(-.46f,-.5f,-.5f),metal);
                    Quad(frontRight,new Vector3(.46f,-.5f,.5f),new Vector3(.46f,-.5f,-.5f),backRight,metal);
                    for(int side=-1;side<=1;side+=2)
                    {
                        float x=side*.45f;
                        Beam(new Vector3(x,-.38f,.46f),new Vector3(x,.03f,.46f),size.x*.035f,metal);
                        Beam(new Vector3(x,.38f,-.46f),new Vector3(x,.79f,-.46f),size.x*.035f,metal);
                        Beam(new Vector3(x,.03f,.46f),new Vector3(x,.79f,-.46f),size.x*.035f,metal);
                    }
                    break;
                case K.ObservatoryDome:
                    Ring(-.50f,.40f,-.16f,.50f,metal);
                    for(int i=0;i<6;i++)
                    {
                        float a=i*Mathf.PI/12,b=(i+1)*Mathf.PI/12;
                        Ring(-.16f+Mathf.Sin(a)*.66f,Mathf.Cos(a)*.50f,-.16f+Mathf.Sin(b)*.66f,Mathf.Cos(b)*.50f,i==0?light:tint);
                    }
                    Beam(new Vector3(-.11f,-.02f,.47f),new Vector3(-.11f,.43f,.22f),size.x*.051f,metal);
                    Beam(new Vector3(.11f,-.02f,.47f),new Vector3(.11f,.43f,.22f),size.x*.051f,metal);
                    break;
                case K.AntennaArray:
                    Box(0,-.39f,0,.35f,.22f,.34f,metal);
                    Beam(new Vector3(0,-.46f,0),new Vector3(0,.48f,0),size.x*.038f,tint);
                    for(int i=0;i<4;i++)
                    {
                        float y=.12f+i*.108f;
                        Beam(new Vector3(-.49f+i*.09f,y,0),new Vector3(.49f-i*.09f,y,0),size.x*.018f,light);
                    }
                    break;
                case K.Airlock:
                    for(int side=-1;side<=1;side+=2)
                    {
                        Box(side*.412f,-.09f,0,.175f,.82f,1,tint);
                        Box(side*.412f,.12f,.51f,.086f,.09f,.07f,light);
                    }
                    Box(0,.41f,0,1,.18f,1,metal);
                    Box(0,.37f,.515f,.60f,.07f,.04f,glass);
                    break;
                case K.InstrumentRack:
                    Supports(.46f,.065f,.41f,.97f); Supports(.46f,.065f,-.41f,.97f);
                    for(int i=-1;i<=1;i++)Box(0,i*.39f,0,1,.083f,1,metal);
                    Box(-.22f,-.12f,.12f,.29f,.37f,.53f,tint);
                    Box(.24f,.19f,.21f,.28f,.25f,.47f,light);
                    Box(.24f,.19f,.461f,.17f,.12f,.053f,glass);
                    break;
            }
        }
    }
}
