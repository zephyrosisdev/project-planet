using UnityEngine;
using K=MassiveArmy.Planetary.SettlementModuleKind;

namespace MassiveArmy.Planetary
{
    internal static class SettlementModuleMeshes
    {
        internal static Vector3 DefaultSize(K kind) => SettlementDistrictModules.GroupOf(kind).HasValue
            ? SettlementDistrictModules.Size(kind)
            : kind switch
        {
            K.Archway or K.Portico => new Vector3(3.9f,3,1.1f),
            K.Balcony => new Vector3(3.1f,1.25f,1.25f),
            K.CoolingTower or K.Silo => new Vector3(2.8f,5.3f,2.8f),
            K.PipeRack or K.Pergola => new Vector3(4.3f,2.4f,1.3f),
            K.Canopy or K.Awning => new Vector3(3.9f,.55f,1.4f),
            K.Skylight or K.SolarPanel => new Vector3(2.1f,.38f,1.45f),
            K.Buttress => new Vector3(.55f,3,1.25f),
            K.LoadingDock => new Vector3(3,.45f,2.2f),
            K.Dormer or K.Cupola => new Vector3(1.6f,1.4f,1.4f),
            K.Chimney or K.VentStack => new Vector3(.72f,2.2f,.72f),
            K.Dish => new Vector3(1.7f,1.35f,1.7f),
            K.Tank => new Vector3(2.6f,2.15f,2.6f),
            K.Sign => new Vector3(2.6f,.56f,.23f),
            K.Bollard => new Vector3(.32f,.88f,.32f),
            K.Planter => new Vector3(1.9f,.53f,.69f),
            K.Trellis => new Vector3(2.2f,2.2f,.26f),
            K.Fence => new Vector3(3,1,.18f),
            K.YardWall => new Vector3(3,1,.30f),
            K.Driveway => new Vector3(3,.06f,5),
            _ => new Vector3(1.85f,1.25f,.37f)
        };

        internal static void Draw(ModularGeometry geometry,SettlementDesignModule module,Vector3 size,Quaternion rotation)
        {
            if(SettlementDistrictModules.GroupOf(module.kind).HasValue)
            {
                SettlementDistrictModuleMeshes.Draw(geometry,module,size,rotation);
                return;
            }
            var tint=module.colour;
            var metal=Color.Lerp(tint,new Color(.19f,.22f,.24f),.55f);
            var light=Color.Lerp(tint,Color.white,.48f);
            var glass=new Color(.25f,.48f,.56f);
            Vector3 Point(float x,float y,float z)=>module.position+rotation*Vector3.Scale(size,new Vector3(x,y,z));
            void Box(float x,float y,float z,float w,float h,float d,Color colour,Quaternion? tilt=null) =>
                geometry.Box(Point(x,y,z),Vector3.Scale(size,new Vector3(w,h,d)),colour,rotation*(tilt??Quaternion.identity));
            void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Color colour)=>
                geometry.Quad(Point(a.x,a.y,a.z),Point(b.x,b.y,b.z),Point(c.x,c.y,c.z),Point(d.x,d.y,d.z),colour);
            void Ring(float y0,float r0,float y1,float r1,Color colour)
            {
                const int faces=12;
                for(int i=0;i<faces;i++)
                {
                    float a=i*Mathf.PI*2/faces,b=(i+1)*Mathf.PI*2/faces;
                    var c=new Vector3(Mathf.Cos(a),0,Mathf.Sin(a));
                    var n=new Vector3(Mathf.Cos(b),0,Mathf.Sin(b));
                    Quad(c*r0+Vector3.up*y0,c*r1+Vector3.up*y1,n*r1+Vector3.up*y1,n*r0+Vector3.up*y0,colour);
                }
            }
            void Posts(float height)
            {
                for(int x=-1;x<=1;x+=2)
                    for(int z=-1;z<=1;z+=2)
                        Box(x*.43f,-.5f+height*.5f,z*.40f,.095f,height,.11f,tint);
            }
            switch(module.kind)
            {
                case K.CustomMesh:
                    if(module.mesh!=null&&module.mesh.isReadable)
                        geometry.Mesh(module.mesh,module.position,size,rotation,tint);
                    break;
                case K.Archway:
                    Box(-.41f,-.28f,0,.18f,.44f,1,tint);
                    Box(.41f,-.28f,0,.18f,.44f,1,tint);
                    const int segments=10;
                    for(int i=0;i<segments;i++)
                    {
                        float a=Mathf.PI*i/segments,b=Mathf.PI*(i+1)/segments;
                        Vector3 P(float angle,float r,float z)=>new Vector3(Mathf.Cos(angle)*r,Mathf.Sin(angle)*r,z);
                        var p=P(a,.32f,.5f);var q=P(b,.32f,.5f);
                        var r=P(b,.50f,.5f);var s=P(a,.50f,.5f);
                        Quad(p,s,r,q,tint);
                        var rear=Vector3.back;
                        Quad(p+rear,q+rear,r+rear,s+rear,tint);
                        Quad(s,s+rear,r+rear,r,light);
                        Quad(p,q,q+rear,p+rear,metal);
                    }
                    break;
                case K.Portico:
                case K.Pergola:
                    Posts(.9f);
                    if(module.kind==K.Pergola)
                    {
                        for(int i=0;i<6;i++)Box(i*.18f-.45f,.44f,0,.07f,.10f,1,tint);
                        break;
                    }
                    Box(0,.43f,0,1,.14f,1,tint);
                    break;
                case K.Balcony:
                    Box(0,-.44f,0,1,.12f,1,tint);
                    for(int i=0;i<=6;i++)Box(i/6f-.5f,-.02f,.45f,.025f,.80f,.075f,metal);
                    Box(0,.39f,.45f,1,.09f,.085f,metal);
                    break;
                case K.Buttress:
                    var a0=new Vector3(-.5f,-.5f,-.5f);var b0=new Vector3(.5f,-.5f,-.5f);
                    var c0=new Vector3(.5f,-.5f,.5f);var d0=new Vector3(-.5f,-.5f,.5f);
                    var a1=new Vector3(-.5f,.5f,-.5f);var b1=new Vector3(.5f,.5f,-.5f);
                    Quad(d0,c0,b1,a1,tint);
                    geometry.Triangle(Point(-.5f,-.5f,-.5f),Point(-.5f,-.5f,.5f),Point(-.5f,.5f,-.5f),metal);
                    geometry.Triangle(Point(.5f,-.5f,-.5f),Point(.5f,.5f,-.5f),Point(.5f,-.5f,.5f),metal);
                    Quad(a0,a1,b1,b0,tint);
                    break;
                case K.Skylight:
                case K.SolarPanel:
                    var tilt=Quaternion.Euler(module.kind==K.SolarPanel?24:0,0,0);
                    Box(0,-.18f,0,.86f,.58f,.70f,metal);
                    Box(0,.15f,0,1,.15f,1,metal,tilt);
                    Box(0,.26f,0,.92f,.08f,.90f,glass,tilt);
                    break;
                case K.Dormer:
                case K.Cupola:
                    Box(0,-.16f,0,.88f,.68f,.88f,tint);
                    Box(0,-.10f,.447f,.56f,.35f,.032f,glass);
                    Box(-.24f,.30f,0,.59f,.12f,1,metal,Quaternion.Euler(0,0,34));
                    Box(.24f,.30f,0,.59f,.12f,1,metal,Quaternion.Euler(0,0,-34));
                    break;
                case K.Chimney:
                case K.VentStack:
                case K.Bollard:
                    Ring(-.5f,.45f,-.38f,.45f,tint);
                    Ring(-.38f,.33f,.37f,.33f,tint);
                    Ring(.37f,.50f,.47f,.50f,light);
                    Ring(.47f,.50f,.47f,0,metal);
                    break;
                case K.Silo:
                case K.CoolingTower:
                    bool silo=module.kind==K.Silo;
                    Ring(-.5f,.49f,-.30f,silo?.49f:.41f,tint);
                    Ring(-.30f,silo?.49f:.41f,.27f,silo?.49f:.31f,tint);
                    Ring(.27f,silo?.49f:.31f,.43f,.45f,light);
                    Ring(.43f,.45f,.50f,silo?0:.43f,metal);
                    if(!silo)Ring(.50f,.43f,.37f,.39f,metal);
                    break;
                case K.Dish:
                    Ring(-.5f,.23f,-.38f,.16f,metal);
                    Ring(-.38f,.10f,.0f,.10f,tint);
                    Ring(-.02f,.11f,.31f,.49f,metal);
                    Ring(.31f,.49f,.13f,.16f,light);
                    Ring(.13f,.16f,.05f,0,light);
                    Ring(.12f,.055f,.49f,.055f,metal);
                    break;
                case K.LoadingDock:
                    Box(0,-.30f,0,1,.4f,1,metal);
                    Box(0,.04f,-.22f,1,.28f,.56f,tint);
                    Box(0,-.16f,.26f,.82f,.22f,.56f,tint,Quaternion.Euler(21,0,0));
                    break;
                case K.Louver:
                    Box(0,0,0,1,1,.28f,metal);
                    for(int i=0;i<5;i++)Box(0,i*.18f-.36f,.23f,.91f,.10f,.41f,tint,Quaternion.Euler(24,0,0));
                    break;
                case K.PipeRack:
                    Posts(.86f);
                    Box(0,.13f,-.24f,1,.13f,.16f,light);
                    Box(0,.35f,.20f,1,.13f,.16f,metal);
                    for(int side=-1;side<=1;side+=2)Box(side*.43f,.28f,0,.085f,.11f,.91f,tint);
                    break;
                case K.Trellis:
                    for(int i=0;i<5;i++)
                    {
                        Box(i*.24f-.48f,0,0,.051f,1,.5f,tint);
                        Box(0,i*.24f-.48f,0,1,.051f,.5f,tint);
                    }
                    break;
                case K.Sign:
                    Box(0,0,0,1,1,1,metal);
                    Box(0,0,.51f,.92f,.76f,.07f,tint);
                    for(int i=-1;i<=1;i++)Box(i*.22f,0,.558f,.11f,.34f,.05f,light);
                    break;
            }
        }
    }
}
