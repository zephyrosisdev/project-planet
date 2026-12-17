using System;
using System.Collections.Generic;
using UnityEngine;

namespace MassiveArmy.Planetary
{
    public enum SettlementBuildingUse
    {
        SuburbanHouse, TerraceHousing, SharedHousing, Shop, Restaurant, Pub,
        Factory, Warehouse, Workshop, Barn, Greenhouse, Farmhouse, OilAndGas, Civic, Research,
        Bungalow, Villa, Duplex, Townhouse, ApartmentBlock, CourtyardHousing, BoardingHouse,
        Bakery, Cafe, MarketHall, Hotel, Offices, ShoppingArcade, ServiceStation, Theatre,
        Foundry, Sawmill, FabricationPlant, ColdStore, LogisticsDepot, VehicleGarage, PowerStation,
        Dairy, Stable, PoultryHouse, GrainMill, OrchardPackhouse, AquacultureHall, AgriculturalCooperative,
        PumpStation, Refinery, TankFarm, Library, Clinic, TownHall, FireStation, School, Observatory, Laboratory
    }

    public enum SettlementFootprint
    {
        Rectangle, LShape, Courtyard, MirroredL, TShape, Cross, HShape, Stepped, EnclosedCourt,
        RearWing, SideCourts, NarrowFront, Sawtooth
    }
    public enum SettlementBuildingGroup { Residential, Commercial, Industrial, Agricultural, Energy, Civic, Research }
    public enum SettlementRoof { ByBuildingType, Flat, Gable, Shed, Sawtooth, Hip, Gambrel, Barrel, Butterfly }
    [Flags]
    public enum SettlementGenerationLocks { None=0, Layout=1, Roof=2, Yard=4, Finishes=8, Modules=16 }
    public enum SettlementYard { None, Garden, FencedDriveway, WalledDriveway }
    public enum SettlementModuleKind
    {
        Awning, BayWindow, Canopy, Chimney, Tank, Planter, Fence, YardWall, Driveway,
        Archway, Portico, Balcony, Buttress, Skylight, Dormer, Cupola, VentStack,
        LoadingDock, Louver, PipeRack, Silo, CoolingTower, SolarPanel, Dish, Pergola,
        Trellis, Bollard, Sign, CustomMesh,
        Porch, WindowShutters, BayRoof, GardenGate,
        Storefront, Marquee, MarketKiosk, TerraceSeating,
        RollerDoor, Gantry, Conveyor, ExhaustBank,
        BarnDoors, Polytunnel, IrrigationRack, FeedTrough,
        Pumpjack, ValveSkid, StorageSphere, FlareStack,
        ClockTower, Colonnade, Monument, AccessibleRamp,
        ObservatoryDome, AntennaArray, Airlock, InstrumentRack
    }

    [Serializable]
    public struct SettlementDesignModule
    {
        public SettlementModuleKind kind;
        public Vector3 position;
        public Vector3 size;
        public float yaw;
        public Color colour;
        public Mesh mesh;
    }

    [CreateAssetMenu(menuName = "Project Planet/Settlement Building Design")]
    public sealed class SettlementBuildingDesign : ScriptableObject
    {
        public SettlementBuildingUse use;
        public int seed;
        public SettlementFootprint footprint;
        public SettlementYard yard;
        public SettlementRoof roof;
        public bool automaticFacade = true;
        [Range(.55f, 1.6f)] public float roofPitch = 1;
        [Range(3, 12)] public int width = 5, depth = 5;
        public bool upperStorey;
        [Range(0, 2)] public int style;
        [Range(0, 2)] public int residentialFinish = 1;
        public List<SettlementDesignModule> modules = new List<SettlementDesignModule>();
        public bool PreviewHasUpperStorey => Plot().HasUpperStorey;
        public static int MinimumFootprintSize(SettlementFootprint shape) => SettlementFootprints.Minimum(shape);
        public static Vector3 ModuleDefaultSize(SettlementModuleKind kind) => SettlementModuleMeshes.DefaultSize(kind);
        public static SettlementBuildingGroup? ModuleGroup(SettlementModuleKind kind) => SettlementDistrictModules.GroupOf(kind);

        public void Generate(SettlementBuildingUse buildingUse, int seed, SettlementGenerationLocks locks=SettlementGenerationLocks.None)
        {
            this.seed=seed;
            use = buildingUse;
            var recipe=SettlementBuildingCatalog.For(use);
            var random = new System.Random(seed);
            var nextFootprint=recipe.Footprints[random.Next(recipe.Footprints.Length)];
            var nextRoof=recipe.Roofs[random.Next(recipe.Roofs.Length)];
            int nextWidth=recipe.Width+random.Next(3)-1, nextDepth=recipe.Depth+random.Next(3)-1;
            bool nextUpper=random.Next(100)<recipe.UpperPercent;
            int nextStyle=random.Next(3), nextFinish=random.Next(3);
            float nextPitch=.7f+(float)random.NextDouble()*.8f;
            int yardVariant=random.Next(4);
            if((locks&SettlementGenerationLocks.Layout)==0)
            {
                footprint=nextFootprint;
                width=Math.Max(nextWidth,SettlementFootprints.Minimum(footprint));
                depth=Math.Max(nextDepth,SettlementFootprints.Minimum(footprint));
                upperStorey=nextUpper;
            }
            if((locks&SettlementGenerationLocks.Roof)==0){roof=nextRoof;roofPitch=nextPitch;}
            if((locks&SettlementGenerationLocks.Yard)==0)
                yard=yardVariant==0?recipe.Yard switch
                {
                    SettlementYard.WalledDriveway=>SettlementYard.FencedDriveway,
                    SettlementYard.FencedDriveway=>SettlementYard.WalledDriveway,
                    _=>recipe.Yard
                }:recipe.Yard;
            if((locks&SettlementGenerationLocks.Finishes)==0){style=nextStyle;residentialFinish=nextFinish;}
            if((locks&SettlementGenerationLocks.Layout)==0&&upperStorey&&!PreviewHasUpperStorey)upperStorey=false;
            if((locks&SettlementGenerationLocks.Modules)!=0)return;
            automaticFacade=false;
            modules.Clear();
            var plot=Plot();
            SettlementDistrictModules.Add(use,recipe.Group,plot,modules,random);
            recipe.AddModules(modules,plot,random,roof);
        }

        internal SettlementPlot Plot()
        {
            var recipe=SettlementBuildingCatalog.For(use);
            int w=Mathf.Clamp(width,3,12), d=Mathf.Clamp(depth,3,12);
            int minimum=SettlementFootprints.Minimum(footprint);
            return new SettlementPlot
            {
                HasBuilding=true,District=DistrictFor(recipe.Architecture),Use=recipe.Architecture,
                Footprint=w>=minimum&&d>=minimum?footprint:SettlementFootprint.Rectangle,Yard=yard,
                WidthCells=w,DepthCells=d,UpperStorey=upperStorey,
                StyleVariant=Mathf.Clamp(style,0,2),Wealth=(SettlementWealth)Mathf.Clamp(residentialFinish,0,2)
            };
        }

        public SettlementDesignModule NewModule(SettlementModuleKind kind)
        {
            if(SettlementDistrictModules.GroupOf(kind).HasValue)
                return SettlementDistrictModules.Place(kind,Plot(),modules);
            return new SettlementDesignModule
            {
                kind=kind,position=new Vector3(0,5.55f,depth*1.5f+.55f),
                size=ModuleDefaultSize(kind),colour=new Color(.72f,.36f,.16f)
            };
        }

        public Mesh BuildPreviewMesh()
        {
            var plot=Plot();
            var geometry = new ModularGeometry();
            var profiles = PlayerBuildingProfiles.Create(true);
            var architecture = new SurvivalSettlementArchitecture(plot);
            foreach (var module in SurvivalSettlementBlueprint.Build(plot, profiles))
            {
                SurvivalSettlementArchitecture.AppendShell(geometry, profiles[(int)module.kind], module, architecture.Wall);
                if(module.kind==PlayerModuleKind.Wall)AddPreviewWindow(geometry,plot,module,architecture);
            }
            architecture.AddExterior(geometry,plot,roof,Mathf.Clamp(roofPitch,.55f,1.6f),automaticFacade);
            foreach (var module in modules) SurvivalSettlementArchitecture.DrawModule(geometry, module);
            return geometry.Build(name + " – settlement building");
        }

        static void AddPreviewWindow(ModularGeometry geometry,SettlementPlot plot,PlayerModuleRecord wall,SurvivalSettlementArchitecture art)
        {
            var rotation=Quaternion.Euler(0,wall.yaw,0);
            var normal=rotation*Vector3.forward;
            var outside=wall.position+normal*.25f;
            float grid=PlayerBuildingProfiles.Grid;
            int x=Mathf.FloorToInt(outside.x/grid+plot.WidthCells*.5f);
            int z=Mathf.FloorToInt(outside.z/grid+plot.DepthCells*.5f);
            if(plot.ContainsCell(x,z))return;
            bool industrial=plot.District==SurvivalDistrict.Industrial||plot.District==SurvivalDistrict.OilAndGas;
            bool broad=plot.District==SurvivalDistrict.Commercial||plot.District==SurvivalDistrict.Research;
            if(industrial&&wall.id%3==0)return;
            var centre=wall.position+Vector3.up*(industrial?2.15f:1.72f)+normal*.072f;
            float width=broad?2.30f:industrial?1.8f:1.24f;
            float height=industrial?.44f:broad?1.30f:.90f;
            geometry.Box(centre,new Vector3(width+.13f,height+.13f,.025f),art.Trim,rotation);
            geometry.Box(centre+normal*.019f,new Vector3(width,height,.018f),art.Glass,rotation);
            if(!industrial)geometry.Box(centre+normal*.032f,new Vector3(.048f,height,.018f),art.Trim,rotation);
        }

        internal static SurvivalDistrict DistrictFor(SettlementBuildingUse use) => use switch
        {
            SettlementBuildingUse.SuburbanHouse or SettlementBuildingUse.TerraceHousing or SettlementBuildingUse.SharedHousing => SurvivalDistrict.Residential,
            SettlementBuildingUse.Shop or SettlementBuildingUse.Restaurant or SettlementBuildingUse.Pub => SurvivalDistrict.Commercial,
            SettlementBuildingUse.Factory or SettlementBuildingUse.Warehouse or SettlementBuildingUse.Workshop => SurvivalDistrict.Industrial,
            SettlementBuildingUse.Barn or SettlementBuildingUse.Greenhouse or SettlementBuildingUse.Farmhouse => SurvivalDistrict.Agriculture,
            SettlementBuildingUse.OilAndGas => SurvivalDistrict.OilAndGas,
            SettlementBuildingUse.Civic => SurvivalDistrict.Civic,
            _ => SurvivalDistrict.Research
        };
    }
}
