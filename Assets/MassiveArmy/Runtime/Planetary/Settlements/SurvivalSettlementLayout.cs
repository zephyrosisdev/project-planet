using System;
using System.Collections.Generic;
using UnityEngine;

namespace MassiveArmy.Planetary
{
    internal enum SurvivalDistrict { Residential, Commercial, Civic, Industrial, Agriculture, Research, OilAndGas, Park }
    internal enum SettlementPublicUse { None, Square, Park, TownHall, Hospital, FireStation, PoliceStation }
    internal enum SettlementWealth { WorkingClass, MiddleClass, Affluent }
    internal enum SurvivalStreetPlan { Grid, Organic, Hybrid }
    internal enum SettlementFieldUse { Grain, Vegetables, Pasture, Orchard, Hay }

    internal readonly struct SettlementField
    {
        internal readonly Vector2 A,B,C,D;
        internal readonly SettlementFieldUse Use;
        internal SettlementField(Vector2 a,Vector2 b,Vector2 c,Vector2 d,SettlementFieldUse use)
        { A=a;B=b;C=c;D=d;Use=use; }
        internal Vector2 At(float u,float v)=>Vector2.Lerp(Vector2.Lerp(A,B,u),Vector2.Lerp(D,C,u),v);
        internal bool Covers(Vector2 point,float margin)
        {
            bool NearOrInside(Vector2 a,Vector2 b)
            {
                var edge=b-a;
                var offset=point-a;
                return edge.x*offset.y-edge.y*offset.x>=-margin*edge.magnitude;
            }
            return NearOrInside(A,B)&&NearOrInside(B,C)&&NearOrInside(C,D)&&NearOrInside(D,A);
        }
    }

    internal struct SettlementStreet
    {
        internal ulong Id;
        internal SurvivalSettlementLayout Layout;
        internal Vector2 A,B,C,D;
        internal float Width,Bend;
        internal bool Exists=>Width>0;
        internal bool Curved=>Bend>0;
        internal Vector3 From=>Point(0).Float;
        internal Vector3 To=>Point(1).Float;
        internal Vector2 At(float t)
        {
            if(!Curved)return Vector2.LerpUnclamped(A,D,t);
            float u=1-t;
            return A*(u*u*u)+B*(3*u*u*t)+C*(3*u*t*t)+D*(t*t*t);
        }
        internal Double3 Point(float t)=>Layout.PreciseDirection(At(t));
        internal int Segments(float step)=>Math.Max(1,Mathf.CeilToInt((D-A).magnitude/step));
    }

    internal struct SettlementPlot
    {
        internal ulong Id, BuildingId, DistrictId, BlockId;
        internal Vector2 A, B, C, D;
        internal Vector2 StreetEdge, FrontLeft, FrontRight;
        internal Vector3 Direction, Access;
        internal Double3 Anchor;
        internal Quaternion Rotation;
        internal float Grade;
        internal int WidthCells, DepthCells;
        internal SurvivalDistrict District;
        internal SettlementWealth Wealth;
        internal SettlementBuildingUse Use;
        internal SettlementFootprint Footprint;
        internal SettlementYard Yard;
        internal SettlementPublicUse PublicUse;
        internal SettlementSeededCatalogue.Variant Design;
        internal int AddonMargin;
        internal int StyleVariant;
        internal int TowerFloors;
        internal bool HasBuilding, UpperStorey, ImprovedParcel;
        internal bool HasPublicSpace => PublicUse is SettlementPublicUse.Park or SettlementPublicUse.Square;
        internal bool HasUpperStorey => UpperStorey && TryStairCell(out _);
        internal float WallHeight => HasUpperStorey ? 6.2f : 3.1f;
        internal float RoofHeight => WallHeight+TowerFloors*3.15f;
        internal ulong FormerBuildingId(int quadrant)
        {
            ulong plot=SurvivalSettlementTerrain.Derive(BlockId,0x504c4f54,(uint)quadrant);
            return SurvivalSettlementTerrain.Derive(plot,0x424c4447,0);
        }
        internal bool Available(Func<ulong,bool> visible)
        {
            if(visible==null)return true;
            if(!visible(BuildingId))return false;
            for(int quadrant=0;quadrant<4;quadrant++)
                if(!visible(FormerBuildingId(quadrant)))return false;
            return true;
        }

        internal int LeftWing => Footprint==SettlementFootprint.Courtyard ? WidthCells/3 : (WidthCells+1)/2;
        internal int RightWing => Footprint==SettlementFootprint.Courtyard ? WidthCells-LeftWing : WidthCells;
        internal int Recess => Footprint==SettlementFootprint.Rectangle ? 0 : DepthCells/2;
        internal bool ContainsCell(int x,int z) => x>=0 && x<WidthCells && z>=0 && z<DepthCells &&
            (Footprint<=SettlementFootprint.Courtyard ? z>=Recess || x<LeftWing || x>=RightWing :
                SettlementFootprints.Contains(Footprint,WidthCells,DepthCells,x,z));

        internal int EntranceColumn()
        {
            int centre=WidthCells/2, front=DepthCells-1;
            for(int shift=0;shift<=centre;shift++)
            {
                if(ContainsCell(centre-shift,front))return centre-shift;
                if(ContainsCell(centre+shift,front))return centre+shift;
            }
            return -1;
        }

        internal bool TryStairCell(out Vector2Int stair)
        {
            stair=new Vector2Int(1,1);
            if(Footprint<=SettlementFootprint.Courtyard)return ContainsCell(1,1)&&ContainsCell(1,2);
            for(int z=1;z<DepthCells-1;z++)
                for(int x=1;x<WidthCells-1;x++)
                {
                    if(!ContainsCell(x,z)||!ContainsCell(x-1,z)||!ContainsCell(x+1,z)||
                        !ContainsCell(x,z-1)||!ContainsCell(x,z+1))continue;
                    if(!ContainsCell(x-1,z-1)||!ContainsCell(x+1,z-1)||
                        !ContainsCell(x-1,z+1)||!ContainsCell(x+1,z+1))continue;
                    stair=new Vector2Int(x,z);
                    return true;
                }
            return false;
        }

        internal void ConfigureDesign()
        {
            int variant=StyleVariant;
            (WidthCells,DepthCells,UpperStorey,Footprint,Yard)=Use switch
            {
                SettlementBuildingUse.SuburbanHouse => (4+(int)Wealth,5,variant!=0,variant==0?SettlementFootprint.Rectangle:SettlementFootprint.LShape,SettlementYard.Garden),
                SettlementBuildingUse.TerraceHousing => (4,6,true,SettlementFootprint.Rectangle,SettlementYard.None),
                SettlementBuildingUse.SharedHousing => (6,6,true,variant==0?SettlementFootprint.Rectangle:SettlementFootprint.Courtyard,SettlementYard.None),
                SettlementBuildingUse.Shop => (5,5,true,SettlementFootprint.Rectangle,SettlementYard.None),
                SettlementBuildingUse.Restaurant => (5,6,true,variant==0?SettlementFootprint.Courtyard:SettlementFootprint.LShape,SettlementYard.None),
                SettlementBuildingUse.Pub => (5,5,true,SettlementFootprint.LShape,SettlementYard.None),
                SettlementBuildingUse.Factory => (8,7,false,variant==1?SettlementFootprint.Rectangle:SettlementFootprint.LShape,SettlementYard.WalledDriveway),
                SettlementBuildingUse.Warehouse => (8,6,false,SettlementFootprint.Rectangle,SettlementYard.FencedDriveway),
                SettlementBuildingUse.Workshop => (6,6,false,SettlementFootprint.LShape,SettlementYard.FencedDriveway),
                SettlementBuildingUse.Barn => (7,6,false,SettlementFootprint.Rectangle,SettlementYard.FencedDriveway),
                SettlementBuildingUse.Greenhouse => (7,6,false,SettlementFootprint.Rectangle,SettlementYard.None),
                SettlementBuildingUse.Farmhouse => (5,6,true,SettlementFootprint.LShape,SettlementYard.Garden),
                SettlementBuildingUse.OilAndGas => (7,6,false,SettlementFootprint.Rectangle,SettlementYard.WalledDriveway),
                _ => (6,6,true,SettlementFootprint.Rectangle,SettlementYard.None)
            };
        }
    }

    internal sealed class SettlementBlock
    {
        internal ulong Id, DistrictId;
        internal int X, Z;
        internal SurvivalDistrict Zoning;
        internal SettlementStreet[] Streets;
        internal SettlementPlot[] Plots;
    }

    // A block is generated independently from globally addressed street vertices in the site's
    // azimuthal equidistant chart. Only individual modules use a planar surface frame.
    internal sealed class SurvivalSettlementLayout
    {
        static readonly SettlementBuildingUse[] FarmOutbuildings={SettlementBuildingUse.Barn,SettlementBuildingUse.Dairy,
            SettlementBuildingUse.Stable,SettlementBuildingUse.PoultryHouse,SettlementBuildingUse.Greenhouse};
        readonly SurvivalSettlementTerrain terrain;
        readonly SurvivalSettlementSettings settings;
        readonly SurvivalSettlementSite site;
        readonly SurvivalRoadReservation roads;
        readonly Vector3 east, north;
        readonly float phase, warp;
        readonly bool corridorCity;
        readonly int farmCells;
        readonly Dictionary<Vector2Int,SettlementField[]> fields=new Dictionary<Vector2Int,SettlementField[]>();
        Dictionary<Vector2Int,SettlementBlock> groundCoverBlocks;
        readonly int extent;
        internal float Spacing { get; }
        internal SurvivalStreetPlan Plan { get; }

        internal SurvivalSettlementLayout(SurvivalSettlementTerrain terrain, SurvivalSettlementSettings settings, SurvivalSettlementSite site,SurvivalRoadReservation roads=null)
        {
            this.terrain = terrain;
            this.settings = settings;
            this.site = site;
            this.roads=roads;
            var demographics = settings.demographics ?? new SurvivalSettlementDemographics();
            CubeSphere.Project(site.Direction, out var face, out _);
            var basis = Vector3.ProjectOnPlane(CubeSphere.Right[(int)face], site.Direction).normalized;
            float randomHeading = (float)Unit(site.Id, 1) * 360;
            var across = Vector3.Cross(site.Direction, basis);
            float sample = Math.Min(100f, site.Radius * .25f) / terrain.Radius;
            var slope = basis * (terrain.BaseHeight((site.Direction + basis * sample).normalized) - terrain.BaseHeight((site.Direction - basis * sample).normalized))
                      + across * (terrain.BaseHeight((site.Direction + across * sample).normalized) - terrain.BaseHeight((site.Direction - across * sample).normalized));
            east = slope.sqrMagnitude > .001f ? Vector3.Cross(site.Direction, slope).normalized : Quaternion.AngleAxis(randomHeading, site.Direction) * basis;
            north = Vector3.Cross(east, site.Direction);
            Spacing = Math.Max(18f, Math.Min(site.Radius * .62f, demographics.blockSpacingMetres));
            extent = Mathf.CeilToInt(site.Radius / Spacing) + 1;
            phase = (float)Unit(site.Id, 2) * Mathf.PI * 2;
            corridorCity=settings.buildingCatalogueVersion>=3;
            if(settings.buildingCatalogueVersion>=4)
                farmCells=Mathf.Clamp(Mathf.FloorToInt(site.Radius/(Spacing*6))*2,2,8);
            float organic = Mathf.Clamp01(site.Grade * 2 + (float)Unit(site.Id, 3) * .45f + demographics.organicLayoutPreference * .5f);
            Plan = organic > .68f ? SurvivalStreetPlan.Organic : organic < .38f ? SurvivalStreetPlan.Grid : SurvivalStreetPlan.Hybrid;
            warp = Plan == SurvivalStreetPlan.Grid ? .035f : Plan == SurvivalStreetPlan.Organic ? .28f : .15f;
            if(settings.buildingCatalogueVersion>=2)warp*=1.35f;
        }

        static double Unit(ulong id, uint ordinal) => (SurvivalSettlementTerrain.Derive(id, 0x4c41594f, ordinal) >> 11) * (1.0 / 9007199254740992.0);
        static ulong Address(ulong parent, uint domain, int x, int z) =>
            SurvivalSettlementTerrain.Derive(SurvivalSettlementTerrain.Derive(parent, domain, unchecked((uint)x)), domain, unchecked((uint)z));

        Vector2Int FarmDistrict(int x,int z)=>new Vector2Int(
            Mathf.FloorToInt((x+farmCells/2)/(float)farmCells),Mathf.FloorToInt((z+farmCells/2)/(float)farmCells));
        Vector2Int Farmyard(Vector2Int district)=>new Vector2Int(
            district.x*farmCells-farmCells/2+(district.x<0?farmCells-1:0),
            district.y*farmCells-farmCells/2+(district.y<0?farmCells-1:0));
        ulong FarmId(Vector2Int district)=>Address(site.Id,0x4641524d,district.x,district.y);
        bool IsFarm(Vector2Int district)
        {
            var point=new Vector2(district.x*farmCells*Spacing,district.y*farmCells*Spacing);
            float radius=Math.Max(site.Radius,Spacing*2.25f);
            float ring=point.sqrMagnitude/(radius*radius);
            if(ring<.43f||ring>1.05f)return false;
            return Unit(FarmId(district),0)<(site.Industry==SettlementIndustry.Agricultural?.83:.57);
        }

        internal void VisitFields(Action<SettlementField> visit)
        {
            if(farmCells==0)return;
            int limit=Mathf.CeilToInt((site.Radius+Spacing)/(Spacing*farmCells))+1;
            for(int z=-limit;z<limit;z++)
            for(int x=-limit;x<limit;x++)
                foreach(var field in Fields(new Vector2Int(x,z)))visit(field);
        }

        internal bool FieldCovers(Vector3 direction,float margin)
        {
            if(farmCells==0)return false;
            var p=ToLocal(direction);
            float reach=margin+Spacing*(1+2*CollectorBend);
            if(p.magnitude>site.Radius+Spacing*farmCells+reach)return false;
            var first=FarmDistrict(Mathf.FloorToInt((p.x-reach)/Spacing),Mathf.FloorToInt((p.y-reach)/Spacing));
            var last=FarmDistrict(Mathf.FloorToInt((p.x+reach)/Spacing),Mathf.FloorToInt((p.y+reach)/Spacing));
            for(int z=first.y;z<=last.y;z++)
            for(int x=first.x;x<=last.x;x++)
                foreach(var field in Fields(new Vector2Int(x,z)))
                    if(field.Covers(p,margin))return true;
            return false;
        }

        SettlementField[] Fields(Vector2Int district)
        {
            if(!IsFarm(district))return Array.Empty<SettlementField>();
            if(fields.TryGetValue(district,out var cached))return cached;
            var result=new List<SettlementField>(3);
            var yard=Farmyard(district);
            int sx=district.x<0?-1:1,sz=district.y<0?-1:1;
            int originX=yard.x+(sx<0?1:0),originZ=yard.y+(sz<0?1:0);
            var id=FarmId(district);
            int variety=(int)(Unit(id,5)*5);
            void Field(int u0,int v0,int u1,int v1,int offset)
            {
                int a=originX+u0*sx,b=originX+u1*sx,c=originZ+v0*sz,d=originZ+v1*sz;
                var southwest=Corner(Math.Min(a,b),Math.Min(c,d));
                var southeast=Corner(Math.Max(a,b),Math.Min(c,d));
                var northeast=Corner(Math.Max(a,b),Math.Max(c,d));
                var northwest=Corner(Math.Min(a,b),Math.Max(c,d));
                float xInset=Math.Min(.22f,7/((u1-u0)*Spacing)),zInset=Math.Min(.22f,7/((v1-v0)*Spacing));
                Vector2 At(float u,float v)=>Point(southwest,southeast,northeast,northwest,u,v);
                var field=new SettlementField(At(xInset,zInset),At(1-xInset,zInset),At(1-xInset,1-zInset),
                    At(xInset,1-zInset),(SettlementFieldUse)((variety+offset)%5));
                var centre=field.At(.5f,.5f);
                if(centre.magnitude<site.Radius*.58f||StreetCovers(ToDirection(centre),1))return;
                if(roads?.RegionalCovers(PreciseDirection(centre)*terrain.Radius,(field.A-field.C).magnitude*.54f)==true)return;
                float low=float.PositiveInfinity,high=float.NegativeInfinity;
                for(int row=0;row<=3;row++)
                for(int column=0;column<=3;column++)
                {
                    float height=terrain.BaseHeight(ToDirection(field.At(column/3f,row/3f)));
                    low=Math.Min(low,height);high=Math.Max(high,height);
                }
                float width=(field.B-field.A).magnitude,depth=(field.D-field.A).magnitude;
                if(low>terrain.OceanHeight+.4f&&high-low<Math.Max(2,Math.Min(width,depth)*.14f))result.Add(field);
            }
            int divider=farmCells/2;
            Field(1,0,farmCells,divider,0);
            Field(0,divider,farmCells,farmCells,1);
            if(divider>1)Field(0,1,1,divider,3);
            return fields[district]=result.ToArray();
        }

        float CollectorBend=>Mathf.Clamp(site.Radius/Spacing*.11f,.35f,2.1f);

        Vector2 Corner(int x, int z)
        {
            if(settings.buildingCatalogueVersion>=SurvivalSettlementSettings.StraightStreetVersion)
                return new Vector2(x*Spacing,z*Spacing);
            if(corridorCity)
            {
                // Long connectors follow a common alignment. Local intersections sit
                // on that alignment and keep their straight block-to-block links.
                float bend=CollectorBend;
                float lateral=(Mathf.Sin(z*.23f+phase)-Mathf.Sin(phase))*bend;
                float forward=(Mathf.Sin(x*.18f-phase)+Mathf.Sin(phase))*bend*.66f;
                return new Vector2((x+lateral)*Spacing,(z+forward)*Spacing);
            }
            // Bounded shear keeps each cell convex. The two arterial axes always meet at
            // the recorded settlement centre, where the inter-settlement corridor terminates.
            float dx = (Mathf.Sin(z * .63f + phase) - Mathf.Sin(phase)) * warp;
            float dz = (Mathf.Sin(x * .57f - phase) + Mathf.Sin(phase)) * warp;
            return new Vector2((x + dx) * Spacing, (z + dz) * Spacing);
        }

        bool Developed(Vector2 point)
        {
            if(!corridorCity)return point.sqrMagnitude<=site.Radius*site.Radius;
            float x=point.x/Math.Max(1,site.Radius),z=point.y/Math.Max(1,site.Radius);
            // An elongated core and two approach corridors leave wedges of undeveloped
            // land between neighbourhoods. The centre is always a legal junction.
            return x*x*.95f+z*z*2.9f<=1 || Mathf.Abs(x)<.23f&&Mathf.Abs(z)<.93f ||
                Mathf.Abs(z-x*.45f)<.15f&&Mathf.Abs(x)<.91f;
        }

        internal Vector3 ToDirection(Vector2 metres)
        {
            double distance = metres.magnitude;
            if (distance < 1e-7) return site.Direction;
            double angle = distance / terrain.Radius;
            var tangent = east * metres.x + north * metres.y;
            return (site.Direction * (float)Math.Cos(angle) + tangent * (float)(Math.Sin(angle) / distance)).normalized;
        }

        internal Double3 PreciseDirection(Vector2 metres)
        {
            double distance=Math.Sqrt((double)metres.x*metres.x+(double)metres.y*metres.y);
            double angle=distance/terrain.Radius;
            var tangent=new Double3(east)*metres.x+new Double3(north)*metres.y;
            var direction=new Double3(site.Direction)*Math.Cos(angle)+tangent*(distance>0?Math.Sin(angle)/distance:0);
            return direction*(1/direction.Magnitude);
        }

        Vector2 ToLocal(Vector3 direction)
        {
            direction.Normalize();
            var v = new Vector2(Vector3.Dot(direction, east), Vector3.Dot(direction, north));
            float length = v.magnitude;
            if (length < 1e-9f) return Vector3.Dot(direction, site.Direction) >= 0 ? Vector2.zero : new Vector2(Mathf.PI * terrain.Radius, 0);
            return v * ((float)Math.Atan2(length, Vector3.Dot(direction, site.Direction)) * terrain.Radius / length);
        }

        internal Vector2Int BlockAt(Vector3 direction)
        {
            var point = ToLocal(direction);
            return new Vector2Int(Mathf.FloorToInt(point.x / Spacing), Mathf.FloorToInt(point.y / Spacing));
        }

        internal bool AllowsGroundCover(Double3 point,Vector3 direction)
        {
            var local=ToLocal(direction);
            int x0=Mathf.FloorToInt(local.x/Spacing),z0=Mathf.FloorToInt(local.y/Spacing);
            groundCoverBlocks??=new Dictionary<Vector2Int,SettlementBlock>();
            if(groundCoverBlocks.Count>=128)groundCoverBlocks.Clear();
            for(int z=z0-1;z<=z0+1;z++)
            for(int x=x0-1;x<=x0+1;x++)
            {
                // Street corners are warped, so the nominal cell alone can miss a plot.
                if(!new SettlementField(Corner(x,z),Corner(x+1,z),Corner(x+1,z+1),Corner(x,z+1),default).Covers(local,1))
                    continue;
                var key=new Vector2Int(x,z);
                if(!groundCoverBlocks.TryGetValue(key,out var block))
                {
                    TryBlock(x,z,out block);
                    groundCoverBlocks.Add(key,block);
                }
                if(block==null)continue;
                foreach(var plot in block.Plots)
                {
                    if(!new SettlementField(plot.A,plot.B,plot.C,plot.D,default).Covers(local,.7f))continue;
                    if(plot.PublicUse==SettlementPublicUse.Park)continue;
                    if(plot.PublicUse!=SettlementPublicUse.None||plot.District!=SurvivalDistrict.Residential&&plot.Yard!=SettlementYard.Garden)
                        return false;
                    if(plot.HasBuilding&&FootprintDistance(plot,point)<2.5)return false;
                    var offset=Double3.Rotate(Quaternion.Inverse(plot.Rotation),point-plot.Anchor);
                    // The gate and access path occupy the front of a residential parcel.
                    if(plot.HasBuilding&&offset.z>0&&Math.Abs(offset.x)<2.5)return false;
                }
            }
            return true;
        }

        internal void CollectBlocks(Vector3 direction, float metres, List<SettlementBlock> result)
        {
            result.Clear();
            var point = ToLocal(direction);
            if (point.magnitude > site.Radius + metres + Spacing) return;
            float reach = Math.Max(0, metres) + 1.4f * Spacing;
            int x0 = Math.Max(-extent, Mathf.FloorToInt((point.x - reach) / Spacing));
            int x1 = Math.Min(extent, Mathf.CeilToInt((point.x + reach) / Spacing));
            int z0 = Math.Max(-extent, Mathf.FloorToInt((point.y - reach) / Spacing));
            int z1 = Math.Min(extent, Mathf.CeilToInt((point.y + reach) / Spacing));
            for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++)
                    if ((Corner(x, z) + Vector2.one * (.5f * Spacing) - point).sqrMagnitude <= reach * reach && TryBlock(x, z, out var block))
                        result.Add(block);
        }

        internal void VisitStreets(Vector3 direction, float metres, float metresPerPixel, Action<SettlementStreet> visit,bool collectorsOnly=false)
        {
            var point=ToLocal(direction);
            float reach=metres+2*Spacing;
            int stride=Math.Max(1,Mathf.CeilToInt(metresPerPixel/Spacing));
            int x0=Math.Max(-extent,Mathf.FloorToInt((point.x-reach)/Spacing));
            int x1=Math.Min(extent,Mathf.CeilToInt((point.x+reach)/Spacing));
            int z0=Math.Max(-extent,Mathf.FloorToInt((point.y-reach)/Spacing));
            int z1=Math.Min(extent,Mathf.CeilToInt((point.y+reach)/Spacing));
            for(int z=z0;z<=z1;z++)
            for(int x=x0;x<=x1;x++)
            {
                bool horizontal=z%stride==0&&(!collectorsOnly||z%4==0),vertical=x%stride==0&&(!collectorsOnly||x%4==0);
                if(!horizontal&&!vertical)continue;
                var a=Corner(x,z);
                if((a-point).sqrMagnitude>reach*reach || !Developed(a))continue;
                if(horizontal){var street=Street(x,z,true,a,Corner(x+1,z));if(street.Exists)visit(street);}
                if(vertical){var street=Street(x,z,false,a,Corner(x,z+1));if(street.Exists)visit(street);}
            }
        }

        internal bool BoundaryCrossesRoad(Double3 from,Double3 to,float padding)
        {
            var centre=(from+to)*.5;
            // Each short section fits inside this radius, including its post or wall thickness.
            float margin=(float)((to-from).Magnitude*.5)+padding;
            return roads?.RegionalCovers(centre,margin)==true||
                StreetCovers(PlanetPrecisionPolicy.Direction(centre),margin);
        }

        internal bool StreetCovers(Vector3 direction,float margin)
        {
            var point=ToLocal(direction);
            if(point.magnitude>site.Radius+margin+Spacing)return false;
            int reach=1+Mathf.CeilToInt((margin+3.5f)/Spacing);
            var cell=new Vector2Int(Mathf.FloorToInt(point.x/Spacing),Mathf.FloorToInt(point.y/Spacing));
            bool Covers(Vector2 a,Vector2 b,float width)
            {
                var edge=b-a;
                var d=point-a-edge*Mathf.Clamp01(Vector2.Dot(point-a,edge)/edge.sqrMagnitude);
                float radius=width*.5f+margin;
                return d.sqrMagnitude<=radius*radius;
            }
            bool CoversStreet(int x,int z,bool eastward,Vector2 a,Vector2 b)
            {
                float width=WidthForStreet(x,z,eastward);
                if(width<=0)return false;
                if(settings.buildingCatalogueVersion<2)return Covers(a,b,width);
                if(!Covers(a,b,width+Spacing*.43f))return false;
                var street=Street(x,z,eastward,a,b);
                if(!Covers(a,b,width+street.Bend*2))return false;
                int segments=street.Segments(3);
                var previous=a;
                for(int i=1;i<=segments;i++)
                {
                    var next=street.At(i/(float)segments);
                    if(Covers(previous,next,width))return true;
                    previous=next;
                }
                return false;
            }
            for(int z=Math.Max(-extent,cell.y-reach);z<=Math.Min(extent,cell.y+reach);z++)
            for(int x=Math.Max(-extent,cell.x-reach);x<=Math.Min(extent,cell.x+reach);x++)
            {
                var a=Corner(x,z);
                if(!Developed(a))continue;
                if(CoversStreet(x,z,true,a,Corner(x+1,z))||CoversStreet(x,z,false,a,Corner(x,z+1)))return true;
            }
            return false;
        }

        internal bool TryBlock(int x, int z, out SettlementBlock block)
        {
            block = null;
            if (x < -extent || x > extent || z < -extent || z > extent) return false;
            Vector2 a = Corner(x, z), b = Corner(x + 1, z), c = Corner(x + 1, z + 1), d = Corner(x, z + 1);
            Vector2 centre = (a + b + c + d) * .25f;
            var farmDistrict=farmCells==0?default:FarmDistrict(x,z);
            bool farm=farmCells!=0&&IsFarm(farmDistrict);
            if(farm ? Farmyard(farmDistrict)!=new Vector2Int(x,z) : !Developed(centre))return false;
            float ground = terrain.BaseHeight(ToDirection(centre));
            if (ground <= terrain.OceanHeight) return false;
            int districtX = Mathf.FloorToInt(x / 4f), districtZ = Mathf.FloorToInt(z / 4f);
            ulong district = Address(site.Id, 0x44495354, districtX, districtZ);
            ulong id = Address(site.Id, 0x424c4f43, x, z);
            float ring = centre.magnitude / Math.Max(1, site.Radius);
            var zone = farm?SurvivalDistrict.Agriculture:Zoning(district, districtX, districtZ);
            var streets = new[] { Street(x, z, true, a, b), Street(x + 1, z, false, b, c),
                Street(x, z + 1, true, d, c), Street(x, z, false, a, d) };
            if(corridorCity&&!Array.Exists(streets,street=>street.Exists))return false;
            if(farm)
            {
                var use=FarmOutbuildings[(int)(Unit(FarmId(farmDistrict),5)*FarmOutbuildings.Length)];
                bool room=Spacing>=27;
                var house=Plot(id,district,zone,a,b,c,d,ring,streets,0,room,SettlementBuildingUse.Farmhouse);
                var shed=room?Plot(id,district,zone,a,b,c,d,ring,streets,1,true,use):default;
                if(!house.HasBuilding||!shed.HasBuilding)
                {
                    var full=Plot(id,district,zone,a,b,c,d,ring,streets,0,false,SettlementBuildingUse.Farmhouse);
                    if(!house.HasBuilding||!shed.HasBuilding&&full.HasBuilding)house=full;
                    shed=default;
                }
                block=new SettlementBlock{X=x,Z=z,Id=id,DistrictId=district,Zoning=zone,Streets=streets,
                    Plots=shed.HasBuilding?new[]{house,shed}:new[]{house}};
                return true;
            }
            var publicUse=PublicSite(x,z,ring,streets);
            if(publicUse!=SettlementPublicUse.None)
                zone=publicUse is SettlementPublicUse.Park or SettlementPublicUse.Square?SurvivalDistrict.Park:SurvivalDistrict.Civic;
            bool split=publicUse==SettlementPublicUse.None&&Spacing>=41 && (zone==SurvivalDistrict.Commercial || zone==SurvivalDistrict.Residential ||
                zone==SurvivalDistrict.Industrial && Unit(id,21)<.25);
            if(settings.buildingCatalogue!=null&&Unit(id,24)<.36)split=false;
            int towerFloors=TowerFloors(id,zone,ring);
            if(towerFloors>0)split=false;
            var first=Plot(id,district,zone,a,b,c,d,ring,streets,0,split,towerFloors:towerFloors,publicUse:publicUse);
            var second=split ? Plot(id,district,zone,a,b,c,d,ring,streets,1,true) : default;
            var plots=split && first.WidthCells>=4 && first.DepthCells>=4 && second.WidthCells>=4 && second.DepthCells>=4
                ? new[] { first,second }
                : new[] { split ? Plot(id,district,zone,a,b,c,d,ring,streets,0,false) : first };
            block = new SettlementBlock { X=x, Z=z, Id=id, DistrictId=district, Zoning=zone, Streets=streets, Plots=plots };
            return true;
        }


        internal bool TryGetNearbyPlot(Double3 point, List<SettlementBlock> scratch, out SettlementPlot result, Func<ulong,bool> visible=null)
        {
            result=default;
            CollectBlocks(PlanetPrecisionPolicy.Direction(point),PlayerBuildingProfiles.Reach+12,scratch);
            double best=PlayerBuildingProfiles.Reach;
            bool occupied=false;
            foreach(var block in scratch) foreach(var plot in block.Plots)
            {
                if(!plot.HasBuilding || !plot.Available(visible)) continue;
                double distance=FootprintDistance(plot,point);
                if(distance<best || (distance==best && (!occupied || plot.Id<result.Id)))
                { best=distance; result=plot; occupied=true; }
            }
            return occupied;
        }

        internal static double FootprintDistance(SettlementPlot plot,Double3 point)
        {
            var local=Double3.Rotate(Quaternion.Inverse(plot.Rotation),point-plot.Anchor);
            double dx=Math.Max(0,Math.Abs(local.x)-plot.WidthCells*PlayerBuildingProfiles.Grid*.5);
            double dz=Math.Max(0,Math.Abs(local.z)-plot.DepthCells*PlayerBuildingProfiles.Grid*.5);
            double dy=Math.Max(0,Math.Max(2.8-local.y,local.y-3.1-plot.RoofHeight));
            return Math.Sqrt(dx*dx+dy*dy+dz*dz);
        }

        SurvivalDistrict Zoning(ulong id, int x, int z)
        {
            if(corridorCity)
            {
                var point=new Vector2((x+.5f)*4*Spacing,(z+.5f)*4*Spacing)/Math.Max(1,site.Radius);
                float best=float.PositiveInfinity;
                SurvivalDistrict selected=SurvivalDistrict.Residential;
                void District(SurvivalDistrict zone,float east,float north,float weight)
                {
                    float cost=(point-new Vector2(east,north)).sqrMagnitude*weight;
                    if(cost<best){best=cost;selected=zone;}
                }
                District(SurvivalDistrict.Commercial,-.05f,.02f,1.15f);
                District(SurvivalDistrict.Residential,.36f,.22f,.86f);
                District(SurvivalDistrict.Residential,-.41f,.11f,.92f);
                District(SurvivalDistrict.Industrial,-.48f,-.38f,.82f);
                if(farmCells==0)
                {
                    District(SurvivalDistrict.Agriculture,.71f,.32f,.68f);
                    District(SurvivalDistrict.Agriculture,-.13f,.68f,.65f);
                }
                District(SurvivalDistrict.OilAndGas,.43f,-.34f,1);
                if(site.IsRegionalCentre)District(SurvivalDistrict.Civic,.02f,-.17f,1.2f);
                if(site.Industry==SettlementIndustry.Research)District(SurvivalDistrict.Research,.25f,.49f,.84f);
                return selected;
            }
            if (x==0 && z==0) return site.IsRegionalCentre?SurvivalDistrict.Civic:SurvivalDistrict.Commercial;
            var district=new Vector2(x+.5f,z+.5f);
            float distance=district.magnitude*4*Spacing/Math.Max(1,site.Radius);
            double draw = Unit(id, 0);
            if(distance<.31f)return draw<.55?SurvivalDistrict.Commercial:SurvivalDistrict.Residential;
            if(distance>.78f&&(district.y>Math.Abs(district.x)*.65f||site.Industry==SettlementIndustry.Agricultural&&draw<.78))
                return SurvivalDistrict.Agriculture;
            if(distance>.60f&&district.x>0&&district.y<0&&(draw<.62||site.Industry==SettlementIndustry.Mining))
                return SurvivalDistrict.OilAndGas;
            if(distance>.44f&&district.x<0&&district.y<0&&(draw<.73||site.Industry==SettlementIndustry.Industrial))
                return SurvivalDistrict.Industrial;
            if(site.Industry==SettlementIndustry.Research&&draw>.78)return SurvivalDistrict.Research;
            if(distance<.52f&&draw<.16)return SurvivalDistrict.Commercial;
            return draw<.08?SurvivalDistrict.Park:SurvivalDistrict.Residential;
        }

        static SettlementWealth Wealth(ulong district,SurvivalDistrict zone)
        {
            double draw=Unit(district,9);
            if(zone==SurvivalDistrict.OilAndGas||zone==SurvivalDistrict.Industrial||zone==SurvivalDistrict.Agriculture)
                return draw<.72?SettlementWealth.WorkingClass:SettlementWealth.MiddleClass;
            return draw<.30?SettlementWealth.WorkingClass:draw<.77?SettlementWealth.MiddleClass:SettlementWealth.Affluent;
        }

        int TowerFloors(ulong block,SurvivalDistrict zone,float ring)
        {
            bool expanded=settings.buildingCatalogueVersion>=SurvivalSettlementSettings.PublicRealmVersion;
            if(settings.buildingCatalogueVersion<5||site.Size<SettlementSize.LargeTown||ring>=(expanded?.68f:.56f)||
                (zone!=SurvivalDistrict.Commercial&&zone!=SurvivalDistrict.Residential))return 0;
            bool downtown=ring<.34f&&zone==SurvivalDistrict.Commercial;
            double chance=expanded?(downtown?.41:zone==SurvivalDistrict.Commercial?.20:.095):
                downtown?.24:zone==SurvivalDistrict.Commercial?.11:.06;
            if(Unit(block,51)>=chance)return 0;
            int ceiling=downtown?(site.Size>=SettlementSize.LargeCity?38:site.Size>=SettlementSize.SmallCity?24:12):12;
            int minimum= downtown&&site.Size>=SettlementSize.SmallCity?11:4;
            return minimum+(int)(Unit(block,52)*(ceiling-minimum+1));
        }

        SettlementPublicUse PublicSite(int x,int z,float ring,SettlementStreet[] streets)
        {
            if(settings.buildingCatalogueVersion<SurvivalSettlementSettings.PublicRealmVersion||
                site.Size<SettlementSize.SmallTown||ring>.78f||!Array.Exists(streets,street=>street.Width>=5))return SettlementPublicUse.None;
            if(x==0&&z==0)return SettlementPublicUse.Square;
            if(x==0&&z==-1)return SettlementPublicUse.TownHall;
            if(x%4!=0||z%4!=0)return SettlementPublicUse.None;
            int choice=((x/4+2*(z/4)+(int)(Unit(site.Id,65)*6))%6+6)%6;
            return choice switch
            {
                0=>SettlementPublicUse.Park,
                1=>SettlementPublicUse.Square,
                2=>site.Size>=SettlementSize.LargeTown?SettlementPublicUse.Hospital:SettlementPublicUse.Park,
                3=>SettlementPublicUse.FireStation,
                4=>SettlementPublicUse.PoliceStation,
                _=>SettlementPublicUse.TownHall
            };
        }

        SettlementStreet Street(int x, int z, bool eastward, Vector2 a, Vector2 b)
        {
            ulong id = Address(site.Id, eastward ? 0x53545258u : 0x5354525au, x, z);
            int row = eastward ? z : x;
            var street=new SettlementStreet{Id=id,Layout=this,A=a,D=b,Width=WidthForStreet(x,z,eastward)};
            if(settings.buildingCatalogueVersion>=SurvivalSettlementSettings.StraightStreetVersion)return street;
            if(corridorCity)
            {
                if(!street.Exists||row%4!=0)return street;
                int sx=eastward?1:0,sz=eastward?0:1;
                street.B=a+(Corner(x+sx,z+sz)-Corner(x-sx,z-sz))/6;
                street.C=b-(Corner(x+2*sx,z+2*sz)-Corner(x,z))/6;
                var side=new Vector2(a.y-b.y,b.x-a.x).normalized;
                street.Bend=Mathf.Max(.001f,Mathf.Max(Mathf.Abs(Vector2.Dot(street.B-a,side)),
                    Mathf.Abs(Vector2.Dot(street.C-a,side)))*.75f);
                return street;
            }
            if(settings.buildingCatalogueVersion<2)return street;
            var delta=b-a;
            var normal=new Vector2(-delta.y,delta.x).normalized;
            int dx=eastward?1:0,dz=eastward?0:1;
            float amplitude=Spacing*(Plan==SurvivalStreetPlan.Organic?.55f:Plan==SurvivalStreetPlan.Hybrid?.36f:.20f);
            if(row%4==0)amplitude*=.65f;
            Vector2 Tangent(int tx,int tz)
            {
                var baseLine=(Corner(tx+dx,tz+dz)-Corner(tx-dx,tz-dz))*.5f;
                float along=eastward?tx:tz;
                float offset=Mathf.Sin(along*1.37f+row*.83f+phase)*amplitude;
                return baseLine+(eastward?Vector2.up:Vector2.left)*offset;
            }
            street.B=a+Tangent(x,z)/3;
            street.C=b-Tangent(x+dx,z+dz)/3;
            street.Bend=Mathf.Max(.001f,Mathf.Max(Mathf.Abs(Vector2.Dot(street.B-a,normal)),Mathf.Abs(Vector2.Dot(street.C-a,normal)))*.75f);
            return street;
        }

        static float StreetWidth(int row)=>row==0?7f:row%4==0?5f:3.4f;

        float WidthForStreet(int x,int z,bool eastward)
        {
            int row=eastward?z:x;
            if(farmCells!=0)
            {
                var first=FarmDistrict(x,z);
                var other=FarmDistrict(x-(eastward?0:1),z-(eastward?1:0));
                if(first==other&&IsFarm(first))return 0;
                if(first!=other&&(IsFarm(first)||IsFarm(other)))return Developed(Corner(x,z))?StreetWidth(row):0;
            }
            if(corridorCity&&!Developed(Corner(x,z)))return 0;
            if(!corridorCity||row%4==0)return StreetWidth(row);
            var point=Corner(x,z)/Math.Max(1,site.Radius);
            if(point.sqrMagnitude<.15f)return 3.4f;
            // Outlying streets branch off the collectors. Rows retained in one
            // neighbourhood need not continue across the entire settlement.
            int along=eastward?x:z;
            int district=along>=0?along/4:(along-3)/4;
            if(Unit(Address(site.Id,eastward?0x53545258u:0x5354525au,row,district),30)<.26)return 0;
            return 3.4f;
        }

        static Vector2 Point(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float u, float v) =>
            Vector2.Lerp(Vector2.Lerp(a, b, u), Vector2.Lerp(d, c, u), v);

        internal static int RoadFrontage(SettlementStreet[] streets)
        {
            int best=0;
            for(int i=1;i<streets.Length;i++)
                if(streets[i].Width>streets[best].Width)best=i;
            return best;
        }

        SettlementPlot Plot(ulong block, ulong district, SurvivalDistrict zone,
            Vector2 a, Vector2 b, Vector2 c, Vector2 d, float ring, SettlementStreet[] streets,int slot,bool split,
            SettlementBuildingUse? farmUse=null,int towerFloors=0,SettlementPublicUse publicUse=SettlementPublicUse.None)
        {
            ulong id=SurvivalSettlementTerrain.Derive(block,0x4c4f5432,(uint)slot);
            float Setback(SettlementStreet street)=>Mathf.Min(.39f,(street.Width*.5f+2.5f+street.Bend)/Spacing);
            float u0=Setback(streets[3]),u1=1-Setback(streets[1]);
            float v0=Setback(streets[0]),v1=1-Setback(streets[2]);
            bool horizontal=streets[0].Exists||streets[2].Exists;
            int frontage=horizontal?(streets[0].Width>=streets[2].Width?0:2):(streets[3].Width>=streets[1].Width?3:1);
            if(settings.buildingCatalogueVersion>=SurvivalSettlementSettings.RoadFrontageVersion)
            {
                frontage=RoadFrontage(streets);
                horizontal=frontage%2==0;
            }
            bool improved=settings.buildingCatalogueVersion>=SurvivalSettlementSettings.PublicRealmVersion;
            if(split&&(horizontal||!improved&&!farmUse.HasValue))
            {
                float middle=(u0+u1)*.5f, gap=1f/Spacing;
                if(slot==0)u1=middle-gap;
                else u0=middle+gap;
            }
            else if(split)
            {
                float middle=(v0+v1)*.5f,gap=1f/Spacing;
                if(slot==0)v1=middle-gap;
                else v0=middle+gap;
            }
            var p = new SettlementPlot { Id=id,BuildingId=SurvivalSettlementTerrain.Derive(id,0x424c4447,0),DistrictId=district,
                BlockId=block,District=zone,Wealth=Wealth(district,zone),StyleVariant=(int)(Unit(id,17)*3),
                ImprovedParcel=improved,
                A=Point(a,b,c,d,u0,v0), B=Point(a,b,c,d,u1,v0), C=Point(a,b,c,d,u1,v1), D=Point(a,b,c,d,u0,v1) };
            Vector2 centre = (p.A+p.B+p.C+p.D)*.25f;
            p.Direction=ToDirection(centre);
            var access=horizontal?Point(a,b,c,d,(u0+u1)*.5f,frontage==0?0:1):
                Point(a,b,c,d,frontage==3?0:1,(v0+v1)*.5f);
            p.Access=ToDirection(access);
            Vector3 forward = Vector3.ProjectOnPlane(east*(access.x-centre.x)+north*(access.y-centre.y),p.Direction).normalized;
            p.Rotation=Quaternion.LookRotation(forward,p.Direction);
            if(p.ImprovedParcel)
            {
                (p.FrontLeft,p.FrontRight)=frontage switch { 0=>(p.B,p.A),1=>(p.C,p.B),2=>(p.D,p.C),_=>(p.A,p.D) };
                p.StreetEdge=access+(centre-access).normalized*(streets[frontage].Width*.5f+.04f);
            }
            double width = Math.Min((p.B-p.A).magnitude,(p.C-p.D).magnitude);
            double depth = Math.Min((p.D-p.A).magnitude,(p.C-p.B).magnitude);
            if(!horizontal)(width,depth)=(depth,width);
            var normal=PreciseDirection(centre);
            var surfacePoint=normal*terrain.Radius;
            if(publicUse is SettlementPublicUse.Park or SettlementPublicUse.Square)
            {
                if(roads?.RegionalCovers(surfacePoint,(float)Math.Sqrt(width*width+depth*depth)*.5f)==true)return p;
                float height=terrain.BaseHeight(normal.Float);
                if(height<=terrain.OceanHeight)return p;
                p.Anchor=normal*(terrain.Radius+(double)height+.12-3);
                p.PublicUse=publicUse;
                return p;
            }
            bool residence=zone==SurvivalDistrict.Residential;
            bool urban=site.Size>=SettlementSize.SmallTown && ring<.65f;
            int useVariant=(int)(Unit(id,22)*3);
            p.Use=zone switch
            {
                SurvivalDistrict.Residential when !urban => SettlementBuildingUse.SuburbanHouse,
                SurvivalDistrict.Residential => split && Unit(block,5)<.73 ? SettlementBuildingUse.TerraceHousing : SettlementBuildingUse.SharedHousing,
                SurvivalDistrict.Commercial => (SettlementBuildingUse)((int)SettlementBuildingUse.Shop+useVariant),
                SurvivalDistrict.Industrial => (SettlementBuildingUse)((int)SettlementBuildingUse.Factory+useVariant),
                SurvivalDistrict.Agriculture => (SettlementBuildingUse)((int)SettlementBuildingUse.Barn+useVariant),
                SurvivalDistrict.Civic => SettlementBuildingUse.Civic,
                SurvivalDistrict.OilAndGas => SettlementBuildingUse.OilAndGas,
                _ => SettlementBuildingUse.Research
            };
            if(farmUse.HasValue)p.Use=SettlementBuildingCatalog.For(farmUse.Value).Architecture;
            if(zone==SurvivalDistrict.Residential && p.Use==SettlementBuildingUse.TerraceHousing)
                p.StyleVariant=(int)(Unit(block,17)*3);
            p.ConfigureDesign();
            var facility=publicUse switch
            {
                SettlementPublicUse.Hospital=>SettlementBuildingUse.Clinic,
                SettlementPublicUse.FireStation=>SettlementBuildingUse.FireStation,
                SettlementPublicUse.TownHall or SettlementPublicUse.PoliceStation=>SettlementBuildingUse.TownHall,
                _=>(SettlementBuildingUse?)null
            };
            var chosenUse=farmUse??facility;
            var design=zone==SurvivalDistrict.Park?null:chosenUse.HasValue?settings.buildingCatalogue?.Pick(chosenUse.Value,Unit(id,29)):
                settings.buildingCatalogue?.Pick(zone,urban,Unit(id,29));
            if(design!=null)
            {
                p.Design=design;
                p.Use=design.Architecture;
                p.StyleVariant=design.Style;
                p.WidthCells=design.Width;
                p.DepthCells=design.Depth;
                p.UpperStorey=design.Upper;
                p.Footprint=design.Footprint;
                p.Yard=design.Yard;
            }
            if(towerFloors>0)
            {
                p.WidthCells=Math.Max(7,p.WidthCells);
                p.DepthCells=Math.Max(7,p.DepthCells);
                p.Footprint=SettlementFootprint.Rectangle;
                p.Yard=SettlementYard.None;
            }
            if(publicUse==SettlementPublicUse.Hospital)
            {
                p.WidthCells=Math.Max(9,p.WidthCells);
                p.DepthCells=Math.Max(7,p.DepthCells);
                p.UpperStorey=true;
            }
            float density=(settings.demographics?.buildingDensity??.78f)*(1-.14f*ring);
            density*=residence&&p.Wealth==SettlementWealth.Affluent?.85f:1.12f;
            int minimum=split&&!farmUse.HasValue?4:3;
            double coverage=design!=null&&!split?.68:.78;
            p.WidthCells=Math.Min(p.WidthCells,(int)(width*coverage/PlayerBuildingProfiles.Grid));
            p.DepthCells=Math.Min(p.DepthCells,(int)(depth*Math.Min(coverage,.72)/PlayerBuildingProfiles.Grid));
            if(p.WidthCells<minimum||p.DepthCells<minimum||!farmUse.HasValue&&(centre.magnitude>site.Radius||
                zone==SurvivalDistrict.Park||publicUse==SettlementPublicUse.None&&towerFloors==0&&Unit(id,4)>=density))return p;
            var rotation=p.Rotation;
            float HeightAt(int x,int z,int columns,int rows)
            {
                var offset=rotation*new Vector3((x-columns*.5f)*PlayerBuildingProfiles.Grid,0,
                    (z-rows*.5f)*PlayerBuildingProfiles.Grid);
                return terrain.BaseHeight((new Double3(offset)*(1/terrain.Radius)+normal).Float);
            }
            while(true)
            {
                int columns=p.WidthCells,rows=p.DepthCells;
                float footprint=PlayerBuildingProfiles.Grid*.5f*Mathf.Sqrt(columns*columns+rows*rows);
                float clearance=p.Yard==SettlementYard.None?1:Mathf.Max(columns,rows)*.45f+1;
                if(design!=null)
                {
                    float halfWidth=columns*PlayerBuildingProfiles.Grid*.5f,halfDepth=rows*PlayerBuildingProfiles.Grid*.5f;
                    p.AddonMargin=Math.Clamp((int)Math.Min(width*.42-halfWidth,depth*.42-halfDepth),0,4);
                    p.Yard=p.ImprovedParcel?(towerFloors>0?SettlementYard.None:design.Yard):
                        p.AddonMargin>=Mathf.Max(.07f*halfWidth*2,.12f*halfDepth*2)+.15f?design.Yard:SettlementYard.None;
                    if(towerFloors==0)
                        p.Footprint=Math.Min(columns,rows)>=SettlementFootprints.Minimum(design.Footprint)
                            ?design.Footprint:SettlementFootprint.LShape;
                    float x=halfWidth+p.AddonMargin,z=halfDepth+p.AddonMargin;
                    clearance=Mathf.Sqrt(x*x+z*z)-footprint+1;
                }
                if(roads?.RegionalCovers(surfacePoint,footprint+clearance)!=true)
                {
                    float h0=HeightAt(0,0,columns,rows),h1=HeightAt(columns,0,columns,rows);
                    float h2=HeightAt(0,rows,columns,rows),h3=HeightAt(columns,rows,columns,rows);
                    float high=Math.Max(Math.Max(h0,h1),Math.Max(h2,h3)),low=Math.Min(Math.Min(h0,h1),Math.Min(h2,h3));
                    float maximumRelief=Math.Min(.38f,settings.maxSlope*PlayerBuildingProfiles.Grid*Math.Max(columns,rows));
                    bool Valid(float minimum,float maximum)=>minimum>terrain.OceanHeight&&maximum-minimum<=maximumRelief;
                    for(int z=0;z<=rows&&Valid(low,high);z++)
                    for(int x=0;x<=columns&&Valid(low,high);x++)
                    {
                        if((z==0||z==rows)&&(x==0||x==columns))continue;
                        float height=HeightAt(x,z,columns,rows);
                        high=Math.Max(high,height);low=Math.Min(low,height);
                    }
                    if(Valid(low,high))
                    {
                        p.Grade=(high-low)/(PlayerBuildingProfiles.Grid*Math.Max(columns,rows));
                        p.Anchor=normal*(terrain.Radius+(double)high+.12-3);
                        p.UpperStorey &= site.Size>=SettlementSize.SmallTown;
                        if(columns>=5&&rows>=5)p.TowerFloors=towerFloors;
                        p.PublicUse=publicUse;
                        p.HasBuilding=true;
                        return p;
                    }
                }
                if(columns<=minimum&&rows<=minimum)return p;
                if(columns>minimum&&(columns>=rows||rows<=minimum))p.WidthCells--;
                else p.DepthCells--;
            }
        }
    }
}
