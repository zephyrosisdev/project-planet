using System;
using System.Collections.Generic;
using UnityEngine;

namespace MassiveArmy.Planetary
{
    // Lightweight ornament on the same modular shell used for construction
    // and headless contacts. The proxy keeps the district's roof and facade.
    internal readonly struct SurvivalSettlementArchitecture
    {
        internal readonly SurvivalDistrict District;
        internal readonly SettlementWealth Wealth;
        internal readonly int Variant;
        internal readonly Color Wall,Roof,Trim,Glass;

        internal SurvivalSettlementArchitecture(SettlementPlot plot)
        {
            District=plot.District;
            Wealth=plot.Wealth;
            Variant=plot.StyleVariant;
            (Color wall,Color roof,Color trim,Color glass) palette=District switch
            {
                SurvivalDistrict.Residential when Wealth==SettlementWealth.WorkingClass =>
                    (new Color(.49f,.27f,.17f),new Color(.30f,.32f,.33f),new Color(.72f,.58f,.35f),new Color(.27f,.29f,.23f)),
                SurvivalDistrict.Residential when Wealth==SettlementWealth.Affluent =>
                    (new Color(.84f,.79f,.65f),new Color(.19f,.24f,.28f),new Color(.96f,.83f,.54f),new Color(.26f,.53f,.61f)),
                SurvivalDistrict.Residential =>
                    (new Color(.66f,.54f,.36f),new Color(.49f,.22f,.16f),new Color(.85f,.72f,.51f),new Color(.32f,.43f,.43f)),
                SurvivalDistrict.Commercial =>
                    (new Color(.33f,.49f,.55f),new Color(.23f,.27f,.32f),new Color(.87f,.51f,.17f),new Color(.27f,.66f,.68f)),
                SurvivalDistrict.Industrial =>
                    (new Color(.40f,.44f,.47f),new Color(.25f,.29f,.34f),new Color(.80f,.46f,.15f),new Color(.37f,.44f,.38f)),
                SurvivalDistrict.OilAndGas =>
                    (new Color(.38f,.43f,.49f),new Color(.24f,.25f,.27f),new Color(.90f,.57f,.20f),new Color(.26f,.40f,.50f)),
                SurvivalDistrict.Agriculture when Variant==0 =>
                    (new Color(.40f,.59f,.46f),new Color(.33f,.60f,.49f),new Color(.79f,.81f,.65f),new Color(.33f,.65f,.51f)),
                SurvivalDistrict.Agriculture =>
                    (new Color(.59f,.31f,.20f),new Color(.45f,.29f,.21f),new Color(.85f,.69f,.45f),new Color(.39f,.55f,.37f)),
                SurvivalDistrict.Civic =>
                    (new Color(.76f,.69f,.53f),new Color(.39f,.34f,.24f),new Color(.96f,.83f,.58f),new Color(.29f,.47f,.57f)),
                _ => (new Color(.61f,.70f,.69f),new Color(.22f,.36f,.43f),new Color(.68f,.86f,.87f),new Color(.30f,.60f,.75f))
            };
            Wall=Color.Lerp(palette.wall,palette.trim,Variant*.09f+(Wealth==SettlementWealth.Affluent?.06f:0));
            Roof=palette.roof;
            Trim=palette.trim;
            Glass=palette.glass;
        }

        internal static int Key(SettlementPlot plot)=>
            ((((int)plot.Use*3+(int)plot.Wealth)*3+plot.StyleVariant)*4+(int)plot.Yard)*16+
            (int)plot.PublicUse+(plot.ImprovedParcel?8:0);

        internal static IEnumerable<Bounds> TowerSections(SettlementPlot plot)
        {
            if(plot.TowerFloors<=0)yield break;
            float width=plot.WidthCells*PlayerBuildingProfiles.Grid;
            float depth=plot.DepthCells*PlayerBuildingProfiles.Grid;
            float bottom=3+plot.WallHeight,top=3+plot.RoofHeight;
            Bounds Section(float w,float d,float low,float high,float x=0)=>
                new Bounds(new Vector3(x,(low+high)*.5f,0),new Vector3(w,high-low,d));
            float Storey(float fraction)=>bottom+Mathf.Clamp(Mathf.RoundToInt(plot.TowerFloors*fraction),1,plot.TowerFloors-1)*3.15f;
            if(plot.TowerFloors<3)
            {
                yield return Section(width*.76f,depth*.83f,bottom,top);
                yield break;
            }
            float middle=Storey(plot.StyleVariant==2?.68f:.62f);
            if(plot.StyleVariant==1)
            {
                yield return Section(width*.82f,depth*.82f,bottom,middle);
                float crown=Mathf.Max(middle,Storey(.86f));
                if(crown>middle+.1f)yield return Section(width*.62f,depth*.65f,middle,crown);
                yield return Section(width*.43f,depth*.46f,crown,top);
            }
            else if(plot.StyleVariant==2)
            {
                yield return Section(width*.83f,depth*.75f,bottom,middle);
                yield return Section(width*.59f,depth*.70f,middle,top,width*.08f);
            }
            else
            {
                float crown=Storey(.88f);
                yield return Section(width*.76f,depth*.83f,bottom,crown);
                yield return Section(width*.82f,depth*.89f,crown,top);
            }
        }

        internal void AppendEnterableTower(ModularGeometry geometry,SettlementPlot plot)
        {
            if(plot.ImprovedParcel)
            {
                foreach(var wall in SurvivalTowerInterior.Build(plot,0,exteriorOnly:true,solidShell:true).Shell)
                    geometry.Box(wall.center+Vector3.up*3,wall.size,Wall);
                AppendTowerModules(geometry,plot,0);
                return;
            }
            int levels=SurvivalTowerInterior.LevelCount(plot);
            for(int level=0;level<levels;level++)
            {
                var floor=SurvivalTowerInterior.Build(plot,level,true);
                var offset=Vector3.up*SurvivalTowerInterior.LevelY(plot,level);
                foreach(var wall in floor.Shell)geometry.Box(wall.center+offset,wall.size,Wall);
            }
            var top=default(Bounds);
            foreach(var section in TowerSections(plot))top=section;
            geometry.Box(new Vector3(top.center.x,top.max.y-.09f,top.center.z),
                new Vector3(top.size.x,.18f,top.size.z),Roof);
        }

        void AppendTowerModules(ModularGeometry geometry,SettlementPlot plot,float origin)
        {
            var roof=Roof;
            var tower=new List<Bounds>(TowerSections(plot));
            if(origin==0&&plot.HasUpperStorey)
                tower.Insert(0,new Bounds(new Vector3(0,7.65f,0),
                    new Vector3(plot.WidthCells*3,3.1f,plot.DepthCells*3)));
            for(int section=0;section<tower.Count;section++)
            {
                var segment=tower[section];
                int floors=Mathf.RoundToInt(segment.size.y/3.15f);
                for(int first=0;first<floors;first+=3)
                {
                    float bottom=segment.min.y+segment.size.y*first/floors+origin;
                    float top=segment.min.y+segment.size.y*Math.Min(first+3,floors)/floors+origin;
                    AppendTowerBand(geometry,segment,bottom,top);
                }
                float y=segment.max.y+origin-.09f;
                var min=segment.min;
                var max=segment.max;
                void Terrace(float left,float right,float back,float front)
                {
                    if(right<=left||front<=back)return;
                    geometry.Box(new Vector3((left+right)*.5f,y,(front+back)*.5f),
                        new Vector3(right-left,.18f,front-back),roof);
                }
                if(section+1==tower.Count)Terrace(min.x,max.x,min.z,max.z);
                else
                {
                    var upper=tower[section+1];
                    float low=Mathf.Clamp(upper.min.x,min.x,max.x),high=Mathf.Clamp(upper.max.x,min.x,max.x);
                    Terrace(min.x,low,min.z,max.z);
                    Terrace(high,max.x,min.z,max.z);
                    Terrace(low,high,min.z,Mathf.Clamp(upper.min.z,min.z,max.z));
                    Terrace(low,high,Mathf.Clamp(upper.max.z,min.z,max.z),max.z);
                }
            }
        }

        void AppendTowerBand(ModularGeometry geometry,Bounds segment,float bottom,float top)
        {
            var centre=new Vector3(segment.center.x,0,segment.center.z);
            float height=top-bottom;
            for(int face=0;face<4;face++)
            {
                var rotation=Quaternion.Euler(0,face*90,0);
                float width=face%2==0?segment.size.x:segment.size.z;
                float depth=face%2==0?segment.extents.z:segment.extents.x;
                Vector3 Point(float x,float y)=>centre+rotation*new Vector3(x,y,depth);
                float half=width*.5f;
                var glazing=Color.Lerp(Glass,Wall,Variant*.18f);
                glazing.a=.47f;
                float trim=Math.Min(.35f,height*.14f);
                geometry.Quad(Point(-half,bottom),Point(half,bottom),Point(half,bottom+trim),Point(-half,bottom+trim),Trim);
                geometry.Quad(Point(-half,bottom+trim),Point(half,bottom+trim),Point(half,top),Point(-half,top),glazing);
                geometry.Quad(Point(half,bottom+trim),Point(-half,bottom+trim),Point(-half,top),Point(half,top),glazing);
            }
        }

        void AppendTower(ModularGeometry geometry,SettlementPlot plot,float origin,bool windows)
        {
            foreach(var section in TowerSections(plot))
            {
                var centre=section.center+Vector3.up*origin;
                var size=section.size;
                geometry.Box(centre,size,section.max.y>=3+plot.RoofHeight-.01f?Color.Lerp(Wall,Roof,.48f):Wall);
                if(!windows||size.y<3)continue;
                var tint=Glass;
                tint.a=.27f;
                int rows=Mathf.Clamp(Mathf.FloorToInt(size.y/3.15f),1,24);
                for(int face=0;face<4;face++)
                {
                    var rotation=Quaternion.Euler(0,face*90,0);
                    float width=face%2==0?size.x:size.z,depth=face%2==0?size.z:size.x;
                    float bottom=centre.y-size.y*.5f;
                    for(int row=0;row<rows;row++)
                    {
                        float y=bottom+(row+.26f)*size.y/rows-centre.y;
                        float h=size.y/rows*.55f,half=width*.43f;
                        Vector3 Point(float x,float height)=>centre+rotation*new Vector3(x,height,depth*.5f+.025f);
                        geometry.Quad(Point(-half,y),Point(half,y),Point(half,y+h),Point(-half,y+h),tint);
                    }
                }
            }
        }

        internal static void AppendShell(ModularGeometry geometry,PlayerModuleProfile profile,PlayerModuleRecord module,Color wall)
        {
            var rotation=Quaternion.Euler(0,module.yaw,0);
            if(profile.Wall)
                foreach(var solid in profile.Shape(module.open))
                    PlayerBuildingWorld.Prism(solid,module.position,rotation,wall,geometry);
            else PlayerBuildingWorld.Append(profile,module.open,false,module.position,rotation,geometry);
        }

        internal void AddExterior(ModularGeometry geometry,SettlementPlot plot,
            SettlementRoof roof=SettlementRoof.ByBuildingType,float pitch=1,bool automaticFacade=true)
        {
            float width=plot.WidthCells*PlayerBuildingProfiles.Grid;
            float depth=plot.DepthCells*PlayerBuildingProfiles.Grid;
            AddVolumes(geometry,plot,width,plot.WallHeight,depth,3,false,plot.TowerFloors>0?SettlementRoof.Flat:roof,pitch);
            if(plot.TowerFloors>0)AppendTower(geometry,plot,0,true);
            void Part(SettlementModuleKind kind,Vector3 position,Vector3 size,Color colour,float yaw=0)
            {
                DrawModule(geometry,new SettlementDesignModule { kind=kind,position=position,size=size,colour=colour,yaw=yaw });
            }
            float front=depth*.5f;
            float frontCentre=0,frontWidth=width;
            if(plot.Footprint>SettlementFootprint.Courtyard)
            {
                int entrance=plot.EntranceColumn(),first=entrance,last=entrance;
                while(plot.ContainsCell(first-1,plot.DepthCells-1))first--;
                while(plot.ContainsCell(last+1,plot.DepthCells-1))last++;
                frontCentre=((first+last+1)*.5f-plot.WidthCells*.5f)*PlayerBuildingProfiles.Grid;
                frontWidth=(last-first+1)*PlayerBuildingProfiles.Grid;
            }
            if(automaticFacade)switch(plot.Use)
            {
                case SettlementBuildingUse.Shop:
                case SettlementBuildingUse.Restaurant:
                case SettlementBuildingUse.Pub:
                    Part(plot.Use==SettlementBuildingUse.Restaurant?SettlementModuleKind.Canopy:SettlementModuleKind.Awning,
                        new Vector3(frontCentre,5.55f,front+.52f),new Vector3(frontWidth*.7f,.46f,1.1f),Trim);
                    if(plot.Use==SettlementBuildingUse.Pub)
                        Part(SettlementModuleKind.BayWindow,new Vector3(frontCentre-frontWidth*.25f,4.5f,front+.16f),new Vector3(2.3f,1.25f,.43f),Glass);
                    break;
                case SettlementBuildingUse.TerraceHousing:
                case SettlementBuildingUse.SuburbanHouse:
                    Part(SettlementModuleKind.BayWindow,new Vector3(frontCentre-frontWidth*.27f,4.5f,front+.12f),new Vector3(1.85f,1.25f,.37f),Glass);
                    break;
                case SettlementBuildingUse.Factory:
                case SettlementBuildingUse.Warehouse:
                case SettlementBuildingUse.Workshop:
                    Part(SettlementModuleKind.Canopy,new Vector3(frontCentre,5.72f,front+.55f),new Vector3(frontWidth*.32f,.28f,1.22f),Trim);
                    break;
            }
            if(plot.ImprovedParcel)
            {
                AddCivicFront(geometry,plot,front);
                return;
            }
            if(plot.Yard==SettlementYard.None)return;
            bool garden=plot.Yard==SettlementYard.Garden;
            var edge=plot.Yard==SettlementYard.WalledDriveway?SettlementModuleKind.YardWall:SettlementModuleKind.Fence;
            float halfWidth=width*.57f, back=-depth*.62f;
            float fenceFront=front+(garden?.85f:1.65f), fenceHeight=garden?.72f:1.05f;
            float gate=garden?1.55f:3.3f;
            // Even-width shells have an entrance half a tile to the right of centre.
            float doorX=(plot.EntranceColumn()+.5f-plot.WidthCells*.5f)*PlayerBuildingProfiles.Grid;
            float left=doorX-gate*.5f,right=doorX+gate*.5f;
            var boundaryTint=Trim;
            void Segment(float x0,float x1,float z)
            {
                Part(edge,new Vector3((x0+x1)*.5f,3+fenceHeight*.5f,z),
                    new Vector3(x1-x0,fenceHeight,.18f),boundaryTint);
            }
            Segment(-halfWidth,left,fenceFront);
            Segment(right,halfWidth,fenceFront);
            Segment(-halfWidth,halfWidth,back);
            foreach(int side in new[]{-1,1})
                Part(edge,new Vector3(side*halfWidth,3+fenceHeight*.5f,(back+fenceFront)*.5f),
                    new Vector3(fenceFront-back,fenceHeight,.18f),Trim,90);
            // Stop the apron at the lot boundary. The open gate and setback face the street.
            Part(SettlementModuleKind.Driveway,new Vector3(doorX,3.01f,front+(fenceFront-front)*.5f+.18f),
                new Vector3(gate*.94f,.055f,fenceFront-front+.36f),new Color(.27f,.25f,.22f));
            if(garden)
            {
                Part(SettlementModuleKind.Planter,new Vector3(-width*.30f,3.19f,back+.62f),new Vector3(width*.30f,.38f,.70f),Wall);
                Part(SettlementModuleKind.Planter,new Vector3(width*.30f,3.19f,back+.62f),new Vector3(width*.30f,.38f,.70f),Wall);
            }
        }

        static void AddCivicFront(ModularGeometry geometry,SettlementPlot plot,float front)
        {
            if(plot.PublicUse<SettlementPublicUse.TownHall)return;
            float width=plot.WidthCells*PlayerBuildingProfiles.Grid;
            float door=(plot.EntranceColumn()+.5f-plot.WidthCells*.5f)*PlayerBuildingProfiles.Grid;
            var colour=plot.PublicUse switch
            {
                SettlementPublicUse.Hospital=>new Color(.83f,.16f,.19f),
                SettlementPublicUse.FireStation=>new Color(.67f,.19f,.10f),
                SettlementPublicUse.PoliceStation=>new Color(.15f,.34f,.62f),
                _=>new Color(.72f,.57f,.26f)
            };
            geometry.Box(new Vector3(door,5.78f,front+.55f),new Vector3(width*.46f,.22f,1.6f),colour);
            if(plot.PublicUse==SettlementPublicUse.Hospital)
            {
                float y=3+plot.WallHeight-.62f;
                geometry.Box(new Vector3(door,y,front+.1f),new Vector3(1.35f,.3f,.12f),colour);
                geometry.Box(new Vector3(door,y,front+.1f),new Vector3(.3f,1.25f,.12f),colour);
            }
            else
            {
                for(int side=-1;side<=1;side+=2)
                    geometry.Box(new Vector3(door+side*width*.21f,4.4f,front+.3f),new Vector3(.28f,2.7f,.28f),colour);
            }
        }

        void AddVolumes(ModularGeometry geometry,SettlementPlot plot,float width,float height,float depth,float ground,bool proxy,
            SettlementRoof chosenRoof=SettlementRoof.ByBuildingType,float pitch=1,bool includeWindows=true)
        {
            var roof=Roof; var wall=Wall; var trim=Trim; var glass=Glass;
            void Section(int x,int endX,int z,int endZ,bool streetFace)
            {
                if(endX<=x||endZ<=z)return;
                float w=width*(endX-x)/plot.WidthCells,d=depth*(endZ-z)/plot.DepthCells;
                float px=width*((x+endX)*.5f/plot.WidthCells-.5f);
                float pz=depth*((z+endZ)*.5f/plot.DepthCells-.5f);
                float top=ground+height;
                float rise=Mathf.Min(w*.20f,height*.60f);
                if(proxy)
                {
                    geometry.Box(new Vector3(px,ground+height*.5f,pz),new Vector3(w,height,d),wall);
                    if(streetFace&&includeWindows)
                    {
                        var pane=glass; pane.a=.42f;
                        for(int i=-1;i<=1;i++)
                        {
                            var corner=new Vector3(px+w*(i*.28f-.07f),ground+height*.465f,pz+d*.512f);
                            var right=Vector3.right*(w*.14f);
                            var up=Vector3.up*(height*.23f);
                            geometry.Quad(corner,corner+right,corner+right+up,corner+up,pane);
                        }
                    }
                }
                if(chosenRoof!=SettlementRoof.ByBuildingType)
                {
                    AddRoof(geometry,chosenRoof,px,pz,w,d,top,rise*pitch,roof,wall,glass);
                    return;
                }
                switch(plot.Use)
                {
                    case SettlementBuildingUse.Factory:
                        for(int i=-1;i<=1;i++)
                            Shed(geometry,px+i*w/3,pz,w/3,d,top,rise*.65f,roof,glass,false);
                        break;
                    case SettlementBuildingUse.Warehouse:
                    case SettlementBuildingUse.Workshop:
                        Shed(geometry,px,pz,w,d,top,rise*.62f,roof,wall,plot.StyleVariant==1);
                        break;
                    case SettlementBuildingUse.SuburbanHouse:
                    case SettlementBuildingUse.TerraceHousing:
                    case SettlementBuildingUse.Pub:
                    case SettlementBuildingUse.Farmhouse:
                    case SettlementBuildingUse.Barn:
                    case SettlementBuildingUse.Greenhouse:
                        Gable(geometry,px,pz,w,d,top,rise,plot.Use==SettlementBuildingUse.Greenhouse?glass:roof,wall);
                        if(streetFace&&(plot.Use==SettlementBuildingUse.Pub||plot.Use==SettlementBuildingUse.TerraceHousing))
                            geometry.Box(new Vector3(px+w*.23f,top+rise*.65f,pz-d*.24f),new Vector3(w*.055f,rise,d*.08f),wall);
                        break;
                    default:
                        geometry.Box(new Vector3(px,top,pz),new Vector3(w,height*.052f,d),roof);
                        if(streetFace)
                            geometry.Box(new Vector3(px,top+height*.03f,pz+d*.48f),new Vector3(w,height*.09f,d*.04f),trim);
                        if(plot.Use==SettlementBuildingUse.OilAndGas)
                            for(int i=-1;i<=1;i++)Tank(geometry,px+i*w*.26f,top,pz,Mathf.Min(w*.102f,d*.16f),height*.34f,trim);
                        if(plot.Use==SettlementBuildingUse.SharedHousing)
                            geometry.Box(new Vector3(px-w*.23f,top+height*.09f,pz),new Vector3(w*.28f,height*.18f,d*.38f),wall);
                        break;
                }
            }
            if(plot.Footprint>SettlementFootprint.Courtyard)
            {
                bool SameRun(int start,int end,int row)
                {
                    if(row<0||row>=plot.DepthCells||plot.ContainsCell(start-1,row)||plot.ContainsCell(end,row))return false;
                    for(int x=start;x<end;x++)if(!plot.ContainsCell(x,row))return false;
                    return true;
                }
                for(int z=0;z<plot.DepthCells;z++)
                    for(int x=0;x<plot.WidthCells;)
                    {
                        if(!plot.ContainsCell(x,z)){x++;continue;}
                        int start=x++;
                        while(plot.ContainsCell(x,z))x++;
                        if(SameRun(start,x,z-1))continue;
                        int finish=z+1;
                        while(SameRun(start,x,finish))finish++;
                        Section(start,x,z,finish,finish==plot.DepthCells);
                    }
                return;
            }
            Section(0,plot.WidthCells,plot.Recess,plot.DepthCells,true);
            if(plot.Recess==0)return;
            Section(0,plot.LeftWing,0,plot.Recess,false);
            Section(plot.RightWing,plot.WidthCells,0,plot.Recess,false);
        }

        static readonly Vector2[] GambrelProfile={new Vector2(-.5f,0),new Vector2(-.27f,.72f),
            new Vector2(0,1),new Vector2(.27f,.72f),new Vector2(.5f,0)};
        static readonly Vector2[] ButterflyProfile={new Vector2(-.5f,1),new Vector2(0,.16f),new Vector2(.5f,1)};
        static readonly Vector2[] BarrelProfile={new Vector2(-.5f,0),new Vector2(-.433f,.50f),
            new Vector2(-.25f,.866f),new Vector2(0,1),new Vector2(.25f,.866f),new Vector2(.433f,.50f),new Vector2(.5f,0)};

        static void AddRoof(ModularGeometry g,SettlementRoof shape,float x,float z,float w,float d,float top,float rise,
            Color roof,Color end,Color glass)
        {
            switch(shape)
            {
                case SettlementRoof.Flat:
                    g.Box(new Vector3(x,top+.08f,z),new Vector3(w,.16f,d),roof);
                    return;
                case SettlementRoof.Gable:
                    Gable(g,x,z,w,d,top,rise,roof,end);
                    return;
                case SettlementRoof.Shed:
                    Shed(g,x,z,w,d,top,rise,roof,end,false);
                    return;
                case SettlementRoof.Sawtooth:
                    int teeth=Mathf.Clamp(Mathf.RoundToInt(w/3),2,5);
                    for(int i=0;i<teeth;i++)Shed(g,x+w*((i+.5f)/teeth-.5f),z,w/teeth,d,top,rise*.65f,roof,glass,false);
                    return;
                case SettlementRoof.Hip:
                    float a=w*.5f,b=d*.5f;
                    var lb=new Vector3(x-a,top,z-b);var rb=new Vector3(x+a,top,z-b);
                    var lf=new Vector3(x-a,top,z+b);var rf=new Vector3(x+a,top,z+b);
                    var back=new Vector3(x,top+rise,z-b*.46f);var front=new Vector3(x,top+rise,z+b*.46f);
                    g.Quad(lf,front,back,lb,roof);g.Quad(rb,back,front,rf,roof);
                    g.Triangle(lb,back,rb,roof);g.Triangle(lf,rf,front,roof);
                    return;
            }
            var profile=shape==SettlementRoof.Barrel?BarrelProfile:shape==SettlementRoof.Butterfly?ButterflyProfile:GambrelProfile;
            for(int i=1;i<profile.Length;i++)
            {
                var left=profile[i-1];var right=profile[i];
                var a=new Vector3(x+w*left.x,top+rise*left.y,z-d*.5f);
                var b=new Vector3(x+w*right.x,top+rise*right.y,z-d*.5f);
                var c=a+Vector3.forward*d;var e=b+Vector3.forward*d;
                g.Quad(c,e,b,a,roof);
                var southA=new Vector3(a.x,top,a.z);var southB=new Vector3(b.x,top,b.z);
                var northA=southA+Vector3.forward*d;var northB=southB+Vector3.forward*d;
                g.Quad(southA,a,b,southB,end);g.Quad(northA,northB,e,c,end);
            }
            if(shape==SettlementRoof.Butterfly)
            {
                float thickness=.12f;
                g.Box(new Vector3(x-w*.5f,top+rise*.5f,z),new Vector3(thickness,rise,d),end);
                g.Box(new Vector3(x+w*.5f,top+rise*.5f,z),new Vector3(thickness,rise,d),end);
            }
        }

        static void Gable(ModularGeometry geometry,float x,float z,float width,float depth,float top,float rise,Color roof,Color facade)
        {
            float w=width*.5f,d=depth*.5f;
            var a=new Vector3(x-w,top,z-d);var b=new Vector3(x+w,top,z-d);
            var c=new Vector3(x+w,top,z+d);var e=new Vector3(x-w,top,z+d);
            var back=new Vector3(x,top+rise,z-d);var front=new Vector3(x,top+rise,z+d);
            geometry.Quad(e,front,back,a,roof);
            geometry.Quad(b,back,front,c,roof);
            geometry.Triangle(a,back,b,facade);
            geometry.Triangle(e,c,front,facade);
        }

        static void Shed(ModularGeometry geometry,float x,float z,float width,float depth,float top,float rise,Color roof,Color end,bool reverse)
        {
            float w=width*.5f,d=depth*.5f;
            var a=new Vector3(x-w,top,z-d);var b=new Vector3(x+w,top,z-d);
            var c=new Vector3(x+w,top,z+d);var e=new Vector3(x-w,top,z+d);
            if(reverse)
            {
                var highA=a+Vector3.up*rise;var highE=e+Vector3.up*rise;
                geometry.Quad(e,highE,highA,a,end);
                geometry.Quad(highE,c,b,highA,roof);
                geometry.Triangle(e,c,highE,end);
                geometry.Triangle(a,highA,b,end);
                return;
            }
            var highB=b+Vector3.up*rise;var highC=c+Vector3.up*rise;
            geometry.Quad(b,highB,highC,c,end);
            geometry.Quad(e,highC,highB,a,roof);
            geometry.Triangle(e,c,highC,end);
            geometry.Triangle(a,highB,b,end);
        }

        static void Tank(ModularGeometry geometry,float x,float y,float z,float radius,float height,Color colour)
        {
            Vector3 centre=new Vector3(x,y,z),rise=Vector3.up*height;
            for(int i=0;i<8;i++)
            {
                float a=i*Mathf.PI*.25f,b=(i+1)*Mathf.PI*.25f;
                var p=centre+new Vector3(Mathf.Cos(a)*radius,0,Mathf.Sin(a)*radius);
                var q=centre+new Vector3(Mathf.Cos(b)*radius,0,Mathf.Sin(b)*radius);
                geometry.Quad(p,p+rise,q+rise,q,colour);
                geometry.Triangle(centre+rise,q+rise,p+rise,colour);
            }
        }

        internal static void DrawModule(ModularGeometry geometry,SettlementDesignModule module)
        {
            var size=new Vector3(Mathf.Max(.02f,module.size.x),Mathf.Max(.02f,module.size.y),Mathf.Max(.02f,module.size.z));
            var rotation=Quaternion.Euler(0,module.yaw,0);
            void Box(Vector3 offset,Vector3 dimensions,Color tint,Quaternion? tilt=null)=>
                geometry.Box(module.position+rotation*offset,dimensions,tint,rotation*(tilt??Quaternion.identity));
            switch(module.kind)
            {
                case SettlementModuleKind.Tank:
                    Tank(geometry,module.position.x,module.position.y-size.y*.5f,module.position.z,
                        Mathf.Min(size.x,size.z)*.5f,size.y,module.colour);
                    break;
                case SettlementModuleKind.Fence:
                    int spans=Mathf.Max(1,Mathf.CeilToInt(size.x/2.5f));
                    for(int i=0;i<=spans;i++)
                        Box(new Vector3(size.x*(i/(float)spans-.5f),0,0),new Vector3(.10f,size.y,size.z),module.colour);
                    foreach(float level in new[]{-.21f,.20f})
                        Box(new Vector3(0,size.y*level,0),new Vector3(size.x,.09f,size.z*.55f),module.colour);
                    break;
                case SettlementModuleKind.Awning:
                case SettlementModuleKind.Canopy:
                    Box(Vector3.zero,new Vector3(size.x,.13f,size.z),module.colour,
                        Quaternion.Euler(module.kind==SettlementModuleKind.Awning?18:0,0,0));
                    Box(new Vector3(0,-size.y*.19f,size.z*.45f),new Vector3(size.x,size.y*.40f,.09f),module.colour);
                    break;
                case SettlementModuleKind.BayWindow:
                    Box(Vector3.zero,size,module.colour);
                    Box(new Vector3(0,-size.y*.48f,size.z*.09f),new Vector3(size.x*1.06f,.12f,size.z*1.10f),new Color(.34f,.31f,.28f));
                    break;
                case SettlementModuleKind.Planter:
                    Box(Vector3.zero,size,module.colour);
                    Box(new Vector3(0,size.y*.51f,0),new Vector3(size.x*.90f,.09f,size.z*.8f),new Color(.23f,.38f,.17f));
                    break;
                case var kind when kind==SettlementModuleKind.Chimney||kind>=SettlementModuleKind.Archway:
                    SettlementModuleMeshes.Draw(geometry,module,size,rotation);
                    break;
                default:
                    Box(Vector3.zero,size,module.colour);
                    break;
            }
        }

        internal static int PitchStep(SettlementPlot plot)=>Mathf.RoundToInt((plot.Design?.Pitch??1)*8);

        internal Mesh BuildProxy(SettlementPlot plot,bool distant)
        {
            var geometry=new ModularGeometry();
            AppendProxy(geometry,plot,distant);
            var mesh=geometry.Build("Settlement district proxy");
            mesh.UploadMeshData(true);
            return mesh;
        }

        internal void AppendProxy(ModularGeometry geometry,SettlementPlot plot,bool distant=false,bool includeWindows=true)
        {
            float grid=PlayerBuildingProfiles.Grid;
            AddVolumes(geometry,plot,distant?1:plot.WidthCells*grid,distant?1:plot.WallHeight,
                distant?1:plot.DepthCells*grid,0,true,plot.TowerFloors>0?SettlementRoof.Flat:plot.Design?.Roof??SettlementRoof.ByBuildingType,
                distant?1:PitchStep(plot)/8f,includeWindows);
            if(plot.TowerFloors>0&&!distant)
            {
                if(plot.ImprovedParcel&&includeWindows)AppendTowerModules(geometry,plot,-3);
                else AppendTower(geometry,plot,-3,includeWindows);
            }
            if(plot.ImprovedParcel&&plot.PublicUse>=SettlementPublicUse.TownHall&&!distant&&includeWindows)
            {
                int first=geometry.VertexCount;
                AddCivicFront(geometry,plot,plot.DepthCells*grid*.5f);
                geometry.TransformVertices(first,Vector3.down*3,Quaternion.identity);
            }
        }

        internal void AddSeededExterior(ModularGeometry geometry,SettlementPlot plot)
        {
            var design=plot.Design;
            AddExterior(geometry,plot,design.Roof,PitchStep(plot)/8f,false);
            float scaleX=plot.WidthCells/(float)design.Width,scaleZ=plot.DepthCells/(float)design.Depth;
            float halfX=plot.WidthCells*PlayerBuildingProfiles.Grid*.5f,halfZ=plot.DepthCells*PlayerBuildingProfiles.Grid*.5f;
            float maxX=halfX+plot.AddonMargin,maxZ=halfZ+plot.AddonMargin;
            float authoredTop=design.Upper?9.2f:6.1f,finishedTop=3+plot.WallHeight;
            foreach(var source in design.Modules)
            {
                if(plot.ImprovedParcel&&source.kind is SettlementModuleKind.Fence or SettlementModuleKind.YardWall or SettlementModuleKind.Driveway)
                    continue;
                var module=source;
                module.position.x*=scaleX;module.position.z*=scaleZ;
                module.size.x*=scaleX;module.size.z*=scaleZ;
                if(source.position.y>=authoredTop-.2f)module.position.y+=finishedTop-authoredTop;
                // Yard furniture only goes where the fitted parcel has space outside the shell.
                bool side=Mathf.Abs(source.position.x)>design.Width*1.5f+.1f;
                if(side)
                {
                    float space=maxX-halfX-.35f;
                    if(space<.85f)continue;
                    module.size.x=Mathf.Min(module.size.x,space);
                    module.position.x=Mathf.Sign(source.position.x)*(halfX+.20f+module.size.x*.5f);
                }
                float angle=module.yaw*Mathf.Deg2Rad;
                float x=(Mathf.Abs(Mathf.Cos(angle))*module.size.x+Mathf.Abs(Mathf.Sin(angle))*module.size.z)*.5f;
                float z=(Mathf.Abs(Mathf.Sin(angle))*module.size.x+Mathf.Abs(Mathf.Cos(angle))*module.size.z)*.5f;
                if(Mathf.Abs(module.position.x)+x>maxX||Mathf.Abs(module.position.z)+z>maxZ)continue;
                DrawModule(geometry,module);
            }
        }
    }
}
