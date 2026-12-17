using System;
using System.Collections.Generic;
using UnityEngine;
using F=MassiveArmy.Planetary.SettlementFootprint;
using R=MassiveArmy.Planetary.SettlementRoof;
using M=MassiveArmy.Planetary.SettlementModuleKind;
using U=MassiveArmy.Planetary.SettlementBuildingUse;
using G=MassiveArmy.Planetary.SettlementBuildingGroup;
using Y=MassiveArmy.Planetary.SettlementYard;

namespace MassiveArmy.Planetary
{
    public static class SettlementBuildingCatalog
    {
        internal sealed class Recipe
        {
            internal readonly G Group;
            internal readonly U Architecture;
            internal readonly int Width, Depth, UpperPercent;
            internal readonly Y Yard;
            internal readonly F[] Footprints;
            internal readonly R[] Roofs;
            readonly M[] modules;

            internal Recipe(G group,U architecture,int width,int depth,int upper,Y yard,F[] footprints,R[] roofs,params M[] modules)
            {
                Group=group;Architecture=architecture;Width=width;Depth=depth;UpperPercent=upper;Yard=yard;
                Footprints=footprints;Roofs=roofs;this.modules=modules;
            }

            internal void AddModules(List<SettlementDesignModule> destination,SettlementPlot plot,System.Random random,R roof)
            {
                var art=new SurvivalSettlementArchitecture(plot);
                var street=new List<int>();
                var occupied=new List<Vector2Int>();
                int front=plot.DepthCells-1,entrance=plot.EntranceColumn();
                for(int z=0;z<plot.DepthCells;z++)
                    for(int x=0;x<plot.WidthCells;x++)
                    {
                        if(!plot.ContainsCell(x,z))continue;
                        occupied.Add(new Vector2Int(x,z));
                        if(z==front&&x!=entrance)street.Add(x);
                    }

                float w=plot.WidthCells*3,d=plot.DepthCells*3,top=3+plot.WallHeight;
                int count=modules.Length-1+random.Next(2);
                for(int i=0;i<count;i++)
                {
                    var kind=modules[i];
                    bool rooftop=kind is M.Chimney or M.Skylight or M.Dormer or M.Cupola or M.VentStack or M.SolarPanel or M.Dish;
                    bool ground=kind is M.Silo or M.CoolingTower or M.PipeRack or M.LoadingDock or M.Pergola or M.Planter or M.Bollard or M.Tank;
                    bool entry=kind is M.Awning or M.Canopy or M.Archway or M.Portico or M.LoadingDock or M.Sign;
                    if(kind==M.Balcony&&!plot.HasUpperStorey)kind=M.BayWindow;
                    if(kind==M.Dormer&&roof==R.Flat)kind=M.Skylight;
                    var tile=occupied[random.Next(occupied.Count)];
                    int column=entry||street.Count==0?entrance:street[(i+random.Next(street.Count))%street.Count];
                    float x=(column+.5f)*3-w*.5f;
                    float z=d*.5f+.15f;
                    float y=kind==M.Sign?5.72f:kind==M.Balcony?6.12f:4.6f;
                    var size=SettlementModuleMeshes.DefaultSize(kind)*( .90f+(float)random.NextDouble()*.20f);
                    if(rooftop)
                    {
                        x=(tile.x+.5f)*3-w*.5f;
                        z=(tile.y+.5f)*3-d*.5f;
                        y=top+size.y*.34f;
                    }
                    if(ground)
                    {
                        if(kind!=M.LoadingDock&&kind!=M.Bollard)
                        {
                            x=(i%2==0?1:-1)*(w*.5f+size.x*.5f+.35f);
                            z=d*.5f-2-i*.7f;
                        }
                        else if(kind==M.Bollard)x+=2;
                        z+=kind==M.LoadingDock?size.z*.5f:.1f;
                        y=3+size.y*.5f;
                    }
                    else if(kind==M.Archway||kind==M.Portico)y=3+size.y*.5f;
                    else if(kind==M.Awning||kind==M.Canopy)y=5.65f;
                    var point=new Vector3(x,y,z);
                    if(!SettlementDistrictModules.Fits(point,size,destination))continue;
                    destination.Add(new SettlementDesignModule
                    {
                        kind=kind,position=point,size=size,colour=kind is M.Skylight or M.Dormer or M.BayWindow?art.Glass:art.Trim,
                        yaw=kind==M.Dish?random.Next(-35,36):0
                    });
                }
            }
        }

        static Recipe Add(G group,U style,int w,int d,int upper,Y yard,F[] footprints,R[] roofs,params M[] modules) =>
            new Recipe(group,style,w,d,upper,yard,footprints,roofs,modules);

        static readonly F[] houses={F.Rectangle,F.LShape,F.MirroredL,F.Stepped,F.RearWing};
        static readonly F[] urban={F.Rectangle,F.NarrowFront,F.MirroredL,F.EnclosedCourt,F.SideCourts};
        static readonly F[] halls={F.Rectangle,F.TShape,F.RearWing,F.Sawtooth,F.LShape};
        static readonly F[] publicBuildings={F.TShape,F.Cross,F.HShape,F.SideCourts,F.EnclosedCourt,F.Courtyard};
        static readonly R[] houseRoofs={R.Gable,R.Hip,R.Gambrel};
        static readonly R[] urbanRoofs={R.Flat,R.Shed,R.Butterfly};
        static readonly R[] hallRoofs={R.Sawtooth,R.Shed,R.Barrel};
        static readonly R[] farmRoofs={R.Gable,R.Gambrel,R.Barrel};
        static readonly R[] civicRoofs={R.Hip,R.Gable,R.Flat};
        static readonly Dictionary<U,Recipe> entries=new Dictionary<U,Recipe>
        {
            [U.SuburbanHouse]=Add(G.Residential,U.SuburbanHouse,5,5,45,Y.Garden,houses,houseRoofs,M.Chimney,M.Pergola,M.BayWindow),
            [U.TerraceHousing]=Add(G.Residential,U.TerraceHousing,4,6,100,Y.None,urban,houseRoofs,M.Dormer,M.BayWindow,M.Chimney),
            [U.SharedHousing]=Add(G.Residential,U.SharedHousing,7,7,100,Y.Garden,publicBuildings,urbanRoofs,M.Balcony,M.Pergola,M.Skylight),
            [U.Shop]=Add(G.Commercial,U.Shop,5,5,60,Y.None,urban,urbanRoofs,M.Sign,M.Louver,M.Awning),
            [U.Restaurant]=Add(G.Commercial,U.Restaurant,6,6,55,Y.None,publicBuildings,civicRoofs,M.Pergola,M.Sign,M.Skylight),
            [U.Pub]=Add(G.Commercial,U.Pub,5,6,85,Y.None,houses,houseRoofs,M.Sign,M.Chimney,M.BayWindow),
            [U.Factory]=Add(G.Industrial,U.Factory,9,8,10,Y.WalledDriveway,halls,hallRoofs,M.LoadingDock,M.VentStack,M.PipeRack,M.Louver),
            [U.Warehouse]=Add(G.Industrial,U.Warehouse,9,7,5,Y.FencedDriveway,halls,hallRoofs,M.LoadingDock,M.Louver,M.Bollard),
            [U.Workshop]=Add(G.Industrial,U.Workshop,6,6,10,Y.FencedDriveway,houses,hallRoofs,M.LoadingDock,M.Louver,M.SolarPanel),
            [U.Barn]=Add(G.Agricultural,U.Barn,7,7,5,Y.FencedDriveway,halls,farmRoofs,M.Cupola,M.Silo,M.Louver),
            [U.Greenhouse]=Add(G.Agricultural,U.Greenhouse,7,8,0,Y.None,halls,farmRoofs,M.Skylight,M.Trellis,M.VentStack),
            [U.Farmhouse]=Add(G.Agricultural,U.Farmhouse,6,6,65,Y.Garden,houses,houseRoofs,M.Chimney,M.Pergola,M.Planter),
            [U.OilAndGas]=Add(G.Energy,U.OilAndGas,8,7,0,Y.WalledDriveway,halls,hallRoofs,M.PipeRack,M.Tank,M.VentStack),
            [U.Civic]=Add(G.Civic,U.Civic,7,7,85,Y.None,publicBuildings,civicRoofs,M.Portico,M.Buttress,M.Cupola),
            [U.Research]=Add(G.Research,U.Research,7,7,75,Y.None,publicBuildings,urbanRoofs,M.Dish,M.Skylight,M.SolarPanel),
            [U.Bungalow]=Add(G.Residential,U.SuburbanHouse,5,4,0,Y.Garden,houses,houseRoofs,M.Pergola,M.Planter,M.Chimney),
            [U.Villa]=Add(G.Residential,U.SuburbanHouse,8,8,90,Y.Garden,publicBuildings,houseRoofs,M.Portico,M.Balcony,M.Pergola,M.Cupola),
            [U.Duplex]=Add(G.Residential,U.TerraceHousing,6,5,80,Y.Garden,houses,houseRoofs,M.Dormer,M.BayWindow,M.Chimney),
            [U.Townhouse]=Add(G.Residential,U.TerraceHousing,4,7,100,Y.None,urban,houseRoofs,M.Balcony,M.BayWindow,M.Dormer),
            [U.ApartmentBlock]=Add(G.Residential,U.SharedHousing,10,8,100,Y.None,publicBuildings,urbanRoofs,M.Balcony,M.Louver,M.SolarPanel),
            [U.CourtyardHousing]=Add(G.Residential,U.SharedHousing,8,8,80,Y.Garden,new[]{F.EnclosedCourt,F.Courtyard,F.SideCourts},civicRoofs,M.Archway,M.Pergola,M.Balcony),
            [U.BoardingHouse]=Add(G.Residential,U.SharedHousing,6,8,85,Y.Garden,urban,houseRoofs,M.Portico,M.Dormer,M.Chimney),
            [U.Bakery]=Add(G.Commercial,U.Shop,4,6,50,Y.None,houses,houseRoofs,M.Awning,M.Sign,M.Chimney),
            [U.Cafe]=Add(G.Commercial,U.Restaurant,5,5,35,Y.None,houses,urbanRoofs,M.Pergola,M.Sign,M.Planter),
            [U.MarketHall]=Add(G.Commercial,U.Shop,9,8,15,Y.None,publicBuildings,hallRoofs,M.Archway,M.Sign,M.Skylight),
            [U.Hotel]=Add(G.Commercial,U.Restaurant,9,8,100,Y.None,publicBuildings,civicRoofs,M.Portico,M.Balcony,M.Sign),
            [U.Offices]=Add(G.Commercial,U.Shop,8,7,100,Y.None,urban,urbanRoofs,M.Louver,M.SolarPanel,M.Portico),
            [U.ShoppingArcade]=Add(G.Commercial,U.Shop,10,7,50,Y.None,publicBuildings,hallRoofs,M.Archway,M.Skylight,M.Sign),
            [U.ServiceStation]=Add(G.Commercial,U.Shop,5,5,0,Y.FencedDriveway,houses,urbanRoofs,M.Canopy,M.Bollard,M.Sign),
            [U.Theatre]=Add(G.Commercial,U.Shop,8,8,75,Y.None,publicBuildings,civicRoofs,M.Portico,M.Sign,M.Buttress),
            [U.Foundry]=Add(G.Industrial,U.Factory,10,8,5,Y.WalledDriveway,halls,hallRoofs,M.VentStack,M.PipeRack,M.Chimney,M.LoadingDock),
            [U.Sawmill]=Add(G.Industrial,U.Workshop,8,8,0,Y.FencedDriveway,halls,farmRoofs,M.Canopy,M.LoadingDock,M.Louver),
            [U.FabricationPlant]=Add(G.Industrial,U.Factory,10,9,10,Y.WalledDriveway,halls,hallRoofs,M.LoadingDock,M.Louver,M.SolarPanel),
            [U.ColdStore]=Add(G.Industrial,U.Warehouse,8,7,0,Y.FencedDriveway,halls,urbanRoofs,M.LoadingDock,M.CoolingTower,M.VentStack),
            [U.LogisticsDepot]=Add(G.Industrial,U.Warehouse,11,8,10,Y.FencedDriveway,halls,hallRoofs,M.LoadingDock,M.Bollard,M.SolarPanel),
            [U.VehicleGarage]=Add(G.Industrial,U.Workshop,7,6,0,Y.FencedDriveway,houses,hallRoofs,M.LoadingDock,M.Sign,M.Louver),
            [U.PowerStation]=Add(G.Industrial,U.Factory,9,8,10,Y.WalledDriveway,halls,urbanRoofs,M.CoolingTower,M.PipeRack,M.VentStack),
            [U.Dairy]=Add(G.Agricultural,U.Barn,7,7,10,Y.FencedDriveway,halls,farmRoofs,M.Tank,M.LoadingDock,M.Cupola),
            [U.Stable]=Add(G.Agricultural,U.Barn,7,6,0,Y.FencedDriveway,halls,farmRoofs,M.Canopy,M.Cupola,M.Louver),
            [U.PoultryHouse]=Add(G.Agricultural,U.Barn,6,9,0,Y.FencedDriveway,halls,farmRoofs,M.Louver,M.Silo,M.VentStack),
            [U.GrainMill]=Add(G.Agricultural,U.Barn,8,7,55,Y.FencedDriveway,halls,farmRoofs,M.Silo,M.LoadingDock,M.VentStack),
            [U.OrchardPackhouse]=Add(G.Agricultural,U.Barn,8,7,10,Y.FencedDriveway,halls,farmRoofs,M.LoadingDock,M.Pergola,M.SolarPanel),
            [U.AquacultureHall]=Add(G.Agricultural,U.Greenhouse,8,9,0,Y.None,halls,hallRoofs,M.Tank,M.VentStack,M.Skylight),
            [U.AgriculturalCooperative]=Add(G.Agricultural,U.Barn,9,8,30,Y.FencedDriveway,publicBuildings,farmRoofs,M.Silo,M.Cupola,M.Sign),
            [U.PumpStation]=Add(G.Energy,U.OilAndGas,6,5,0,Y.FencedDriveway,houses,urbanRoofs,M.PipeRack,M.Tank,M.Louver),
            [U.Refinery]=Add(G.Energy,U.OilAndGas,11,9,5,Y.WalledDriveway,halls,hallRoofs,M.CoolingTower,M.PipeRack,M.VentStack,M.Tank),
            [U.TankFarm]=Add(G.Energy,U.OilAndGas,8,6,0,Y.FencedDriveway,halls,urbanRoofs,M.Tank,M.PipeRack,M.Tank,M.Bollard),
            [U.Library]=Add(G.Civic,U.Civic,8,8,80,Y.None,publicBuildings,civicRoofs,M.Portico,M.Skylight,M.Buttress),
            [U.Clinic]=Add(G.Civic,U.Civic,7,7,65,Y.None,publicBuildings,urbanRoofs,M.Canopy,M.Sign,M.SolarPanel),
            [U.TownHall]=Add(G.Civic,U.Civic,8,7,90,Y.None,publicBuildings,civicRoofs,M.Portico,M.Cupola,M.Buttress),
            [U.FireStation]=Add(G.Civic,U.Workshop,8,6,55,Y.FencedDriveway,halls,hallRoofs,M.LoadingDock,M.Sign,M.VentStack),
            [U.School]=Add(G.Civic,U.Civic,10,8,80,Y.WalledDriveway,publicBuildings,civicRoofs,M.Canopy,M.Pergola,M.Bollard),
            [U.Observatory]=Add(G.Research,U.Research,6,6,65,Y.None,publicBuildings,civicRoofs,M.Dish,M.Cupola,M.SolarPanel),
            [U.Laboratory]=Add(G.Research,U.Research,8,7,80,Y.None,publicBuildings,urbanRoofs,M.Skylight,M.VentStack,M.Louver)
        };

        internal static Recipe For(U use) => entries[use];
        public static G GroupOf(U use) => For(use).Group;
    }
}
