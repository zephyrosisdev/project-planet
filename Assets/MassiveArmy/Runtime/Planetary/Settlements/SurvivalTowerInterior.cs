using System;
using System.Collections.Generic;
using UnityEngine;

namespace MassiveArmy.Planetary
{
    internal static class SurvivalTowerInterior
    {
        internal const float DoorZ=.22f, CabX=1.37f, CabZ=-1.03f;
        const float West=-2.68f, StairEast=0, Back=-2.65f, Turn=-1.67f, Landing=1.85f;
        const float ShaftWest=.25f, ShaftEast=2.49f, ShaftBack=-2.28f;

        internal readonly struct Ramp
        {
            internal readonly float Left,Right,BackY,FrontY;
            internal Ramp(float left,float right,float backY,float frontY)
            {Left=left;Right=right;BackY=backY;FrontY=frontY;}
            internal const float BackZ=Turn,FrontZ=Landing;
        }

        internal sealed class Floor
        {
            internal readonly List<Bounds> Shell=new List<Bounds>();
            internal readonly List<Bounds> Glass=new List<Bounds>();
            internal readonly List<Bounds> Plates=new List<Bounds>();
            internal readonly List<Bounds> Fixtures=new List<Bounds>();
            internal readonly List<Bounds> Doors=new List<Bounds>();
            internal readonly List<Ramp> Stairs=new List<Ramp>();
            internal Vector3 Panel;
            internal IEnumerable<Bounds> Collision()
            {
                foreach(var box in Shell)yield return box;
                foreach(var box in Glass)yield return box;
                foreach(var box in Plates)yield return box;
                foreach(var box in Fixtures)yield return box;
                foreach(var box in Doors)yield return box;
            }
        }

        static int Podium(SettlementPlot plot)=>plot.HasUpperStorey?2:1;
        internal static int LevelCount(SettlementPlot plot)=>Podium(plot)+plot.TowerFloors;
        internal static float LevelY(SettlementPlot plot,int level)=>
            3+Math.Min(level,Podium(plot))*3.1f+Math.Max(0,level-Podium(plot))*3.15f;
        internal static int LevelAt(SettlementPlot plot,float y)
        {
            int podium=Podium(plot);
            int level=y<3+plot.WallHeight?Mathf.FloorToInt((y-3)/3.1f):
                podium+Mathf.FloorToInt((y-3-plot.WallHeight)/3.15f);
            return Mathf.Clamp(level,0,LevelCount(plot)-1);
        }
        internal static Vector3 LandingPoint(SettlementPlot plot,int level)=>
            new Vector3(CabX,LevelY(plot,level)+.055f,.92f);
        internal static Double3 World(SettlementPlot plot,Vector3 local)=>
            plot.Anchor+Double3.Rotate(plot.Rotation,new Double3(local));
        internal static Vector3 Local(SettlementPlot plot,Double3 world)=>
            Double3.Rotate(Quaternion.Inverse(plot.Rotation),world-plot.Anchor).Float;

        internal static bool AtPanel(SettlementPlot plot,Double3 point,out int level)
        {
            var local=Local(plot,point);
            level=LevelAt(plot,local.y+.12f);
            var panel=LandingPoint(plot,level);
            return local.z>=DoorZ+.24f&&local.z<1.73f&&Math.Abs(local.x-panel.x)<.72f&&Math.Abs(local.y-panel.y)<.28f;
        }

        internal static Bounds Box(float x0,float x1,float y0,float y1,float z0,float z1)=>
            new Bounds(new Vector3((x0+x1)*.5f,(y0+y1)*.5f,(z0+z1)*.5f),new Vector3(x1-x0,y1-y0,z1-z0));
        internal static BuildSolid Solid(Bounds bounds)
        {
            var a=bounds.min;var b=bounds.max;
            return BuildSolid.Box(a.x,b.x,a.z,b.z,a.y,b.y);
        }

        static Bounds ShellAt(SettlementPlot plot,float y)
        {
            if(y>=3+plot.WallHeight)
                foreach(var section in SurvivalSettlementArchitecture.TowerSections(plot))
                    if(y<section.max.y)return section;
            return new Bounds(Vector3.zero,new Vector3(plot.WidthCells*PlayerBuildingProfiles.Grid,0,plot.DepthCells*PlayerBuildingProfiles.Grid));
        }

        internal static float WildlifeDepth(SettlementPlot plot,Double3 point)
        {
            var local=Local(plot,point);
            if(local.y<-.5f||local.y>3+plot.RoofHeight+.25f)return 0;
            var limits=ShellAt(plot,Math.Min(local.y,3+plot.RoofHeight-.01f));
            return Math.Max(0,Math.Min(limits.extents.x-Math.Abs(local.x-limits.center.x),
                limits.extents.z-Math.Abs(local.z-limits.center.z)));
        }

        internal static Floor Build(SettlementPlot plot,int level,bool exteriorOnly=false,bool interiorOnly=false,bool solidShell=false)
        {
            var floor=new Floor();
            float y=LevelY(plot,level),height=LevelY(plot,level+1)-y;
            var footprint=ShellAt(plot,y+height*.5f);
            float l=footprint.min.x,r=footprint.max.x,b=footprint.min.z,f=footprint.max.z;
            const float wall=.18f;
            void OutsideWall(bool alongX,float a,float end,float edge,bool entrance)
            {
                void Part(List<Bounds> list,float lo,float hi,float down,float up,float thickness=wall)
                {
                    if(hi-lo<.015f||up-down<.015f)return;
                    list.Add(alongX?Box(lo,hi,down,up,edge-thickness*.5f,edge+thickness*.5f):
                        Box(edge-thickness*.5f,edge+thickness*.5f,down,up,lo,hi));
                }
                if(entrance)
                {
                    Part(floor.Shell,a,-1.1f,0,height);
                    Part(floor.Shell,1.1f,end,0,height);
                    Part(floor.Shell,-1.1f,1.1f,2.35f,height);
                    return;
                }
                if(solidShell){Part(floor.Shell,a,end,0,height);return;}
                Part(floor.Shell,a,end,0,.83f);
                Part(floor.Shell,a,end,2.39f,height);
                int panes=Math.Max(1,Mathf.FloorToInt((end-a)/2.65f));
                for(int i=0;i<=panes;i++)
                {
                    float at=Mathf.Lerp(a,end,i/(float)panes);
                    Part(floor.Shell,Math.Max(a,at-.15f),Math.Min(end,at+.15f),.83f,2.39f);
                    if(!exteriorOnly&&i<panes)Part(floor.Glass,at+.15f,Mathf.Lerp(a,end,(i+1f)/panes)-.15f,.83f,2.39f,.045f);
                }
            }
            if(!interiorOnly)
            {
                OutsideWall(true,l,r,f,level==0);
                OutsideWall(true,l,r,b,false);
                OutsideWall(false,b,f,l,false);
                OutsideWall(false,b,f,r,false);
            }
            if(exteriorOnly)return floor;

            void Plate(float x0,float x1,float z0,float z1)=>floor.Plates.Add(Box(x0,x1,-.18f,0,z0,z1));
            void Fixture(float x0,float x1,float y0,float y1,float z0,float z1)=>floor.Fixtures.Add(Box(x0,x1,y0,y1,z0,z1));
            if(level==0)floor.Plates.Add(Box(l,r,-3,0,b,f));
            else
            {
                Plate(l,West,b,f); Plate(ShaftEast,r,b,f);
                Plate(West,StairEast,b,Back); Plate(West,StairEast,Landing,f);
                Plate(StairEast,ShaftWest,b,f);
                Plate(ShaftWest,ShaftEast,b,ShaftBack); Plate(ShaftWest,ShaftEast,DoorZ,f);
                Fixture(West-.08f,West+.08f,0,.95f,Back,Landing-.25f);
                Fixture(StairEast-.08f,StairEast+.08f,0,.95f,Back,Landing-.25f);
                Fixture(West,StairEast,0,.95f,Back-.10f,Back+.08f);
            }
            int levels=LevelCount(plot);
            if(level+1<levels)
            {
                float half=height*.5f;
                floor.Stairs.Add(new Ramp(West,West+1.27f,half,0));
                floor.Stairs.Add(new Ramp(West+1.41f,StairEast,half,height));
                Fixture(West,StairEast,half-.16f,half,Back,Turn);
                Fixture(West+1.27f,West+1.41f,half+.015f,half+.88f,Turn,Landing-.10f);
            }
            else floor.Plates.Add(Box(l,r,height-.18f,height,b,f));

            for(int side=0;side<2;side++)
            {
                float x=side==0?ShaftWest:ShaftEast;
                Fixture(x-.09f,x+.09f,0,height,ShaftBack,DoorZ);
            }
            Fixture(ShaftWest,ShaftEast,0,height,ShaftBack-.1f,ShaftBack+.1f);
            // The car opening is closed to free walking. A controlled ride crosses it at each stop.
            floor.Doors.Add(Box(ShaftWest,ShaftEast,0,height,DoorZ-.08f,DoorZ+.08f));
            floor.Panel=new Vector3(ShaftEast-.15f,1.13f,DoorZ+.105f);
            if(r-ShaftEast>2.1f)
            {
                Fixture(ShaftEast+.85f,r-.46f,0,.75f,b+.6f,b+1.25f);
                if(f>3.7f)Fixture(ShaftEast+.85f,r-.46f,0,.83f,2.9f,3.55f);
            }
            if(l<West-2.2f)
                Fixture(l+.65f,West-.6f,0,.8f,b+1.35f,b+2.05f);
            return floor;
        }

        internal static void DrawFloor(ModularGeometry geometry,SettlementPlot plot,int level,bool collision)
        {
            var floor=Build(plot,level,interiorOnly:!collision,solidShell:collision);
            var offset=Vector3.up*LevelY(plot,level);
            void Draw(IEnumerable<Bounds> boxes,Color color)
            {
                foreach(var box in boxes)geometry.Box(box.center+offset,box.size,color);
            }
            if(collision)
            {
                Draw(floor.Shell,Color.white);
                Draw(floor.Glass,Color.white);
            }
            Draw(floor.Plates,new Color(.44f,.45f,.41f));
            Draw(floor.Fixtures,new Color(.43f,.38f,.31f));
            if(collision)Draw(floor.Doors,Color.white);
            if(!collision)
            {
                var plate=floor.Panel+offset;
                geometry.Box(plate,new Vector3(.19f,.32f,.055f),new Color(.13f,.23f,.27f,.65f));
                geometry.Text(level.ToString(),new Vector3(CabX,2.18f,DoorZ+.11f)+offset,.28f,new Color(.88f,.92f,.8f,.65f),Quaternion.identity);
                geometry.Box(new Vector3(1.15f,LevelY(plot,level+1)-LevelY(plot,level)-.22f,2.6f)+offset,
                    new Vector3(1.8f,.045f,.32f),new Color(.91f,.87f,.70f,.9f));
            }
            foreach(var ramp in floor.Stairs)
            {
                if(collision)
                {
                    var a=new Vector3(ramp.Left,ramp.BackY,Ramp.BackZ)+offset;
                    var b=new Vector3(ramp.Left,ramp.FrontY,Ramp.FrontZ)+offset;
                    var right=Vector3.right*(ramp.Right-ramp.Left);
                    geometry.Quad(a,b,b+right,a+right,Color.white);
                    continue;
                }
                const int treads=10;
                for(int step=0;step<treads;step++)
                {
                    float z0=Mathf.Lerp(Ramp.BackZ,Ramp.FrontZ,step/(float)treads);
                    float z1=Mathf.Lerp(Ramp.BackZ,Ramp.FrontZ,(step+1f)/treads);
                    float top=Mathf.Lerp(ramp.BackY,ramp.FrontY,(step+.5f)/treads);
                    var tread=Box(ramp.Left,ramp.Right,top-.20f,top,z0,z1);
                    geometry.Box(tread.center+offset,tread.size,new Color(.52f,.54f,.49f));
                }
            }
        }
    }

    [Serializable]
    internal struct SurvivalTowerRide
    {
        public ulong tower;
        public Double3 anchor;
        public Quaternion rotation;
        public Vector3 start;
        public float destination,elapsed, travelSeconds;
        public int sourceLevel,targetLevel;
        const float Boarding=.62f, Exit=.74f;
        internal bool Arrived=>elapsed>=Boarding+travelSeconds+Exit;
        internal bool InShaft=>elapsed>=Boarding&&elapsed<Boarding+travelSeconds;

        internal static SurvivalTowerRide Start(SettlementPlot plot,Double3 point,int level,int target)
        {
            var from=SurvivalTowerInterior.Local(plot,point);
            float y=SurvivalTowerInterior.LandingPoint(plot,target).y;
            return new SurvivalTowerRide{tower=plot.BuildingId,anchor=plot.Anchor,rotation=plot.Rotation,start=from,
                destination=y,sourceLevel=level,targetLevel=target,travelSeconds=Math.Max(1.2f,
                    Math.Abs(SurvivalTowerInterior.LevelY(plot,target)-SurvivalTowerInterior.LevelY(plot,level))/6+.8f)};
        }

        internal float CarHeight=>Mathf.Lerp(start.y,destination,Mathf.SmoothStep(0,1,(elapsed-Boarding)/travelSeconds));
        internal Double3 Car=>anchor+Double3.Rotate(rotation,new Double3(SurvivalTowerInterior.CabX,CarHeight-.035f,SurvivalTowerInterior.CabZ));
        internal Double3 Departure=>anchor+Double3.Rotate(rotation,new Double3(start));
        internal float DoorOpening(int floor)
        {
            if(tower==0)return 0;
            if(floor==sourceLevel)return 1-Mathf.SmoothStep(0,1,(elapsed-Boarding*.72f)/(Boarding*.28f));
            if(floor==targetLevel)return Mathf.SmoothStep(0,1,(elapsed-Boarding-travelSeconds+.18f)/.18f);
            return 0;
        }

        internal Double3 Position
        {
            get
            {
                var cabin=new Vector3(SurvivalTowerInterior.CabX,CarHeight,SurvivalTowerInterior.CabZ);
                var exit=new Vector3(cabin.x,destination,.96f);
                var local=elapsed<Boarding?Vector3.Lerp(start,cabin,Mathf.SmoothStep(0,1,elapsed/Boarding)):
                    Vector3.Lerp(cabin,exit,Mathf.SmoothStep(0,1,(elapsed-Boarding-travelSeconds)/Exit));
                return anchor+Double3.Rotate(rotation,new Double3(local));
            }
        }
    }
}
