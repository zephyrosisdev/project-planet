using System;
using UnityEngine;

namespace MassiveArmy.Planetary
{
    internal static class SurvivalSettlementParcel
    {
        internal static void Append(ModularGeometry geometry,SettlementPlot plot,SurvivalSettlementLayout layout,
            SurvivalSettlementTerrain terrain,Func<Double3,float,float> heightModifier)
        {
            var inverse=Quaternion.Inverse(plot.Rotation);
            Vector3 Chart(Vector2 uv)=>(inverse*(layout.PreciseDirection(uv)*terrain.Radius-plot.Anchor).Float);
            var corners=new[]{Chart(plot.A),Chart(plot.B),Chart(plot.C),Chart(plot.D)};
            var left=Chart(plot.FrontLeft);
            var right=Chart(plot.FrontRight);
            var street=Chart(plot.StreetEdge);
            float halfWidth=plot.WidthCells*PlayerBuildingProfiles.Grid*.5f;
            float halfDepth=plot.DepthCells*PlayerBuildingProfiles.Grid*.5f;
            float door=plot.HasBuilding&&plot.TowerFloors==0?
                (plot.EntranceColumn()+.5f-plot.WidthCells*.5f)*PlayerBuildingProfiles.Grid:0;
            Vector3 At(float x,float z,float lift=.07f)
            {
                var guess=plot.Anchor+Double3.Rotate(plot.Rotation,new Double3(x,0,z));
                var direction=guess*(1/guess.Magnitude);
                float height=terrain.BaseHeight(direction.Float);
                if(heightModifier!=null)height=heightModifier(direction,height);
                float y=(inverse*(direction*(terrain.Radius+(double)height+lift)-plot.Anchor).Float).y;
                if(plot.HasBuilding)
                {
                    float setback=Math.Max(Math.Abs(x)-halfWidth,Math.Abs(z)-halfDepth);
                    y=Mathf.Lerp(y,3+lift-.095f,1-Mathf.SmoothStep(0,1,Mathf.Clamp01(setback/2.4f)));
                }
                return new Vector3(x,y,z);
            }

            bool grass=plot.PublicUse==SettlementPublicUse.Park||plot.Yard==SettlementYard.Garden||
                plot.District==SurvivalDistrict.Residential;
            var surface=grass?new Color(.36f,.46f,.25f,0):new Color(.44f,.42f,.38f,0);
            var paving=new Color(.61f,.56f,.46f,0);
            int columns=Mathf.Clamp(Mathf.CeilToInt((corners[1]-corners[0]).magnitude/3.5f),2,24);
            int rows=Mathf.Clamp(Mathf.CeilToInt((corners[3]-corners[0]).magnitude/3.5f),2,24);
            var points=new Vector3[(columns+1)*(rows+1)];
            for(int row=0;row<=rows;row++)
            for(int column=0;column<=columns;column++)
            {
                float u=column/(float)columns,v=row/(float)rows;
                var p=Vector3.Lerp(Vector3.Lerp(corners[0],corners[1],u),Vector3.Lerp(corners[3],corners[2],u),v);
                points[row*(columns+1)+column]=At(p.x,p.z);
            }
            for(int row=0;row<rows;row++)
            for(int column=0;column<columns;column++)
            {
                int index=row*(columns+1)+column;
                geometry.Quad(points[index],points[index+columns+1],points[index+columns+2],points[index+1],surface);
            }

            Vector3 Front(float x)=>Vector3.Lerp(left,right,Mathf.InverseLerp(left.x,right.x,x));
            var gate=Front(door);
            float pathWidth=plot.Yard is SettlementYard.FencedDriveway or SettlementYard.WalledDriveway?3.2f:1.55f;
            void Path(Vector3 from,Vector3 to,float width,bool meetsRoad=false)
            {
                var across=Vector3.Cross(Vector3.up,(to-from).normalized)*(width*.5f);
                int steps=Mathf.Clamp(Mathf.CeilToInt((to-from).magnitude/1.2f),2,32);
                Vector3 Edge(float t,float side)
                {
                    var p=Vector3.Lerp(from,to,t)+across*side;
                    float lift=meetsRoad?Mathf.Lerp(.095f,.17f,Mathf.SmoothStep(0,1,t)):.095f;
                    return At(p.x,p.z,lift);
                }
                for(int i=0;i<steps;i++)
                {
                    float a=i/(float)steps,b=(i+1f)/steps;
                    geometry.Quad(Edge(a,-1),Edge(b,-1),Edge(b,1),Edge(a,1),paving);
                }
            }
            if(street.z>gate.z+.05f)
            {
                // The last row meets the same raised asphalt surface as the close street mesh.
                street.x=gate.x;
                Path(gate,street,pathWidth,true);
            }
            if(plot.HasBuilding)
            {
                Path(new Vector3(door,0,halfDepth),gate,pathWidth);
                var wood=new Color(.47f,.37f,.28f,0);
                VisitBoundary(plot,layout,terrain,heightModifier,(centre,size,rotation)=>geometry.Box(centre,size,wood,rotation));
                return;
            }

            Path(gate,Vector3.zero,2.8f);
            var stone=new Color(.66f,.63f,.56f,0);
            var dark=new Color(.36f,.28f,.22f,0);
            float span=Math.Min((right-left).magnitude,Math.Abs(left.z)*2);
            if(plot.PublicUse==SettlementPublicUse.Square)
            {
                var centre=At(0,0);
                geometry.Box(centre+Vector3.up*.12f,new Vector3(span*.24f,.24f,span*.24f),stone);
                geometry.Box(centre+Vector3.up*.67f,new Vector3(span*.12f,1.05f,span*.12f),stone);
                geometry.Box(centre+Vector3.up*1.25f,new Vector3(span*.105f,.16f,span*.105f),new Color(.23f,.45f,.53f,0));
            }
            else
            {
                Path(Vector3.left*span*.38f,Vector3.right*span*.38f,1.85f);
                for(int row=-1;row<=1;row++)
                for(int side=-1;side<=1;side+=2)
                {
                    var ground=At(side*span*.33f,row*span*.25f);
                    geometry.Box(ground+Vector3.up*1.22f,new Vector3(.32f,2.44f,.32f),dark);
                    geometry.Box(ground+Vector3.up*2.75f,new Vector3(1.8f,1.45f,1.8f),
                        new Color(.28f,.46f,.22f,0),Quaternion.Euler(0,45,0));
                }
            }
            foreach(int side in new[]{-1,1})
            {
                var bench=At(side*span*.23f,span*.13f);
                geometry.Box(bench+Vector3.up*.45f,new Vector3(1.75f,.14f,.48f),dark);
                geometry.Box(bench+Vector3.up*.23f,new Vector3(1.25f,.46f,.27f),stone);
                var light=At(side*span*.28f,-span*.28f);
                geometry.Box(light+Vector3.up*1.45f,new Vector3(.13f,2.9f,.13f),dark);
                geometry.Box(light+Vector3.up*2.95f,new Vector3(.38f,.22f,.38f),new Color(.89f,.82f,.58f,.55f));
            }
        }

        internal static void VisitBoundary(SettlementPlot plot,SurvivalSettlementLayout layout,
            SurvivalSettlementTerrain terrain,Func<Double3,float,float> heightModifier,
            Action<Vector3,Vector3,Quaternion> emit,bool collision=false)
        {
            if(!plot.ImprovedParcel||plot.Yard==SettlementYard.None)return;
            var inverse=Quaternion.Inverse(plot.Rotation);
            Vector3 Chart(Vector2 uv)=>(inverse*(layout.PreciseDirection(uv)*terrain.Radius-plot.Anchor).Float);
            var corners=new[]{Chart(plot.A),Chart(plot.B),Chart(plot.C),Chart(plot.D)};
            var left=Chart(plot.FrontLeft);
            var right=Chart(plot.FrontRight);
            float halfWidth=plot.WidthCells*PlayerBuildingProfiles.Grid*.5f;
            float halfDepth=plot.DepthCells*PlayerBuildingProfiles.Grid*.5f;
            float door=plot.HasBuilding&&plot.TowerFloors==0?
                (plot.EntranceColumn()+.5f-plot.WidthCells*.5f)*PlayerBuildingProfiles.Grid:0;
            Vector3 At(float x,float z,float lift=.07f)
            {
                var guess=plot.Anchor+Double3.Rotate(plot.Rotation,new Double3(x,0,z));
                var direction=guess*(1/guess.Magnitude);
                float height=terrain.BaseHeight(direction.Float);
                if(heightModifier!=null)height=heightModifier(direction,height);
                float y=(inverse*(direction*(terrain.Radius+(double)height+lift)-plot.Anchor).Float).y;
                if(plot.HasBuilding)
                {
                    float setback=Math.Max(Math.Abs(x)-halfWidth,Math.Abs(z)-halfDepth);
                    y=Mathf.Lerp(y,3+lift-.095f,1-Mathf.SmoothStep(0,1,Mathf.Clamp01(setback/2.4f)));
                }
                return new Vector3(x,y,z);
            }

            Vector3 Front(float x)=>Vector3.Lerp(left,right,Mathf.InverseLerp(left.x,right.x,x));
            float pathWidth=plot.Yard==SettlementYard.Garden?1.55f:3.2f;
            bool wall=plot.Yard==SettlementYard.WalledDriveway;
            float height=wall?1.22f:.91f;
            Vector3 Ground(Vector3 point)=>At(point.x,point.z);
            Double3 World(Vector3 point)=>plot.Anchor+Double3.Rotate(plot.Rotation,new Double3(point.x,0,point.z));
            bool Blocked(Vector3 a,Vector3 b)=>layout.BoundaryCrossesRoad(World(a),World(b),.45f);
            void Post(Vector3 point,float size)
            {
                emit(Ground(point)+Vector3.up*(height*.5f),new Vector3(size,height,size),Quaternion.identity);
            }
            void Rail(Vector3 a,Vector3 b,float y,float thickness)
            {
                if(collision)
                {
                    var low=Ground(a);
                    var high=Ground(b);
                    var along=new Vector3(high.x-low.x,0,high.z-low.z);
                    if(along.sqrMagnitude<.0025f)return;
                    float bottom=Math.Min(low.y,high.y)-.05f,top=Math.Max(low.y,high.y)+height;
                    var centre=(low+high)*.5f;
                    centre.y=(bottom+top)*.5f;
                    emit(centre,new Vector3(along.magnitude,top-bottom,wall?.22f:.10f),
                        Quaternion.FromToRotation(Vector3.right,along.normalized));
                    return;
                }
                var start=Ground(a)+Vector3.up*y;
                var end=Ground(b)+Vector3.up*y;
                var delta=end-start;
                if(delta.sqrMagnitude<.0025f)return;
                emit((start+end)*.5f,new Vector3(delta.magnitude,thickness,wall?.22f:.10f),
                    Quaternion.FromToRotation(Vector3.right,delta.normalized));
            }
            void Fence(Vector3 a,Vector3 b)
            {
                int spans=Math.Max(1,Mathf.CeilToInt((b-a).magnitude/3.5f));
                bool lastClear=false;
                for(int i=0;i<spans;i++)
                {
                    var start=Vector3.Lerp(a,b,i/(float)spans);
                    var end=Vector3.Lerp(a,b,(i+1f)/spans);
                    if(Blocked(start,end))
                    {
                        if(lastClear)Post(start,.15f);
                        lastClear=false;
                        continue;
                    }
                    Post(start,.15f);
                    Rail(start,end,wall?height*.5f:height*.72f,wall?height:.12f);
                    if(!wall&&!collision)Rail(start,end,height*.36f,.10f);
                    lastClear=true;
                }
            }
            Vector3 hingeLeft=Front(door-pathWidth*.5f),hingeRight=Front(door+pathWidth*.5f);
            Fence(left,hingeLeft);
            Fence(hingeRight,right);
            for(int side=0;side<4;side++)
            {
                var a=corners[side];var b=corners[(side+1)%4];
                if(Math.Min(a.z,b.z)>=Math.Min(left.z,right.z)-.12f)continue;
                Fence(a,b);
            }
            // Leave the through route open, with each gate leaf turned into the yard.
            foreach(var hinge in new[]{hingeLeft,hingeRight})
            {
                if(Blocked(hinge,hinge))continue;
                Post(hinge,.24f);
                var end=hinge-Vector3.forward*(pathWidth*.48f);
                if(Blocked(hinge,end))continue;
                Rail(hinge,end,height*.68f,.14f);
                if(!collision)Rail(hinge,end,height*.37f,.12f);
                Post(end,.085f);
            }
        }
    }
}
