using System;
using System.Collections.Generic;
using UnityEngine;
using K=MassiveArmy.Planetary.SettlementModuleKind;
using U=MassiveArmy.Planetary.SettlementBuildingUse;

namespace MassiveArmy.Planetary
{
    internal static class SettlementDistrictModules
    {
        enum Mount { Facade, Entry, Roof, Yard, Forecourt }

        readonly struct Part
        {
            internal readonly Mount Surface;
            internal readonly Vector3 Size;
            internal Part(Mount surface,float width,float height,float depth)
            {
                Surface=surface;
                Size=new Vector3(width,height,depth);
            }
        }

        const int PartsPerDistrict=4;
        static readonly Part[] Parts=
        {
            new Part(Mount.Entry,3.4f,3.0f,1.9f),    // Porch
            new Part(Mount.Facade,2.1f,1.1f,.24f), // Window shutters
            new Part(Mount.Roof,2.5f,1.6f,1.8f),   // Bay roof
            new Part(Mount.Forecourt,2.9f,1.35f,.35f),
            new Part(Mount.Facade,2.7f,2.25f,.34f), // Storefront
            new Part(Mount.Entry,3.5f,.64f,1.35f),
            new Part(Mount.Yard,2.65f,2.45f,2.1f),
            new Part(Mount.Forecourt,3.5f,1.05f,2.1f),
            new Part(Mount.Facade,2.55f,2.65f,.28f), // Roller door
            new Part(Mount.Yard,4.6f,3.65f,2.1f),
            new Part(Mount.Yard,4.6f,1.45f,1.22f),
            new Part(Mount.Roof,3.25f,1.45f,1.35f),
            new Part(Mount.Facade,2.7f,2.45f,.32f), // Barn doors
            new Part(Mount.Yard,3.55f,2.4f,4.6f),
            new Part(Mount.Yard,3.25f,1.45f,1.7f),
            new Part(Mount.Forecourt,2.2f,.74f,1.1f),
            new Part(Mount.Yard,4.25f,3.5f,2.5f), // Pumpjack
            new Part(Mount.Forecourt,3.05f,1.35f,1.7f),
            new Part(Mount.Yard,3.35f,4.1f,3.35f),
            new Part(Mount.Yard,1.6f,5.7f,1.6f),
            new Part(Mount.Roof,2.9f,3.5f,2.9f), // Clock tower
            new Part(Mount.Entry,3.65f,3.25f,1.7f),
            new Part(Mount.Forecourt,1.55f,2.15f,1.55f),
            new Part(Mount.Forecourt,1.65f,.44f,3.45f),
            new Part(Mount.Roof,3.7f,2.25f,3.7f), // Observatory dome
            new Part(Mount.Roof,2.8f,2.85f,2.15f),
            new Part(Mount.Entry,3.3f,2.95f,1.45f),
            new Part(Mount.Forecourt,2.4f,1.8f,1.25f)
        };

        static int Index(K kind)=>(int)kind-(int)K.Porch;
        static Part Info(K kind)=>Parts[Index(kind)];
        internal static SettlementBuildingGroup? GroupOf(K kind)
        {
            int index=Index(kind);
            return index<0||index>=Parts.Length?null:(SettlementBuildingGroup)(index/PartsPerDistrict);
        }

        internal static Vector3 Size(K kind)=>Info(kind).Size;

        internal static bool Fits(Vector3 point,Vector3 size,List<SettlementDesignModule> modules)
        {
            foreach(var previous in modules)
            {
                var separation=point-previous.position;
                var bounds=(size+previous.size)*.5f+Vector3.one*.12f;
                if(Mathf.Abs(separation.x)<bounds.x&&Mathf.Abs(separation.y)<bounds.y&&Mathf.Abs(separation.z)<bounds.z)
                    return false;
            }
            return true;
        }

        static K Signature(U use)=>use switch
        {
            U.SuburbanHouse or U.Bungalow or U.BoardingHouse => K.Porch,
            U.TerraceHousing or U.Townhouse => K.WindowShutters,
            U.SharedHousing or U.ApartmentBlock or U.Duplex => K.BayRoof,
            U.Villa or U.CourtyardHousing => K.GardenGate,
            U.Shop or U.Bakery or U.Offices or U.ShoppingArcade => K.Storefront,
            U.Theatre or U.Hotel or U.Pub or U.ServiceStation => K.Marquee,
            U.MarketHall => K.MarketKiosk,
            U.Cafe or U.Restaurant => K.TerraceSeating,
            U.Warehouse or U.ColdStore or U.VehicleGarage => K.RollerDoor,
            U.Workshop or U.FabricationPlant => K.Gantry,
            U.Sawmill or U.LogisticsDepot => K.Conveyor,
            U.Factory or U.PowerStation or U.Foundry => K.ExhaustBank,
            U.Barn or U.Stable or U.Farmhouse => K.BarnDoors,
            U.Greenhouse or U.AquacultureHall => K.Polytunnel,
            U.OrchardPackhouse or U.AgriculturalCooperative => K.IrrigationRack,
            U.Dairy or U.PoultryHouse or U.GrainMill => K.FeedTrough,
            U.OilAndGas => K.Pumpjack,
            U.PumpStation => K.ValveSkid,
            U.TankFarm => K.StorageSphere,
            U.Refinery => K.FlareStack,
            U.TownHall => K.ClockTower,
            U.Civic or U.Library or U.School => K.Colonnade,
            U.FireStation => K.Monument,
            U.Clinic => K.AccessibleRamp,
            U.Observatory => K.ObservatoryDome,
            U.Research => K.AntennaArray,
            U.Laboratory => K.Airlock,
            _ => throw new ArgumentOutOfRangeException(nameof(use))
        };

        internal static void Add(U use,SettlementBuildingGroup group,SettlementPlot plot,
            List<SettlementDesignModule> modules,System.Random random)
        {
            K signature=Signature(use);
            int first=(int)K.Porch+(int)group*PartsPerDistrict;
            int start=random.Next(PartsPerDistrict);
            if(TryPlace(signature,plot,modules,random,out var landmark))modules.Add(landmark);
            int desired=random.Next(1,3);
            for(int i=0;i<PartsPerDistrict&&desired>0;i++)
            {
                var kind=(K)(first+(start+i)%PartsPerDistrict);
                if(kind==signature||!TryPlace(kind,plot,modules,random,out var part))continue;
                modules.Add(part);
                desired--;
            }
        }

        internal static SettlementDesignModule Place(K kind,SettlementPlot plot,List<SettlementDesignModule> modules)
        {
            TryPlace(kind,plot,modules,null,out var part);
            return part;
        }

        static bool TryPlace(K kind,SettlementPlot plot,List<SettlementDesignModule> modules,System.Random random,
            out SettlementDesignModule part)
        {
            var info=Info(kind);
            var art=new SurvivalSettlementArchitecture(plot);
            float grid=PlayerBuildingProfiles.Grid,w=plot.WidthCells*grid,d=plot.DepthCells*grid;
            int entranceColumn=plot.EntranceColumn();
            float entrance=(entranceColumn+.5f)*grid-w*.5f;
            float top=3+plot.WallHeight;
            float spread=random==null?1:.91f+(float)random.NextDouble()*.18f;
            var size=info.Size*spread;
            var placed=new SettlementDesignModule
            {
                kind=kind,size=size,colour=kind is K.ObservatoryDome or K.StorageSphere or K.Polytunnel?art.Roof:art.Trim
            };
            bool found=false;
            float best=float.PositiveInfinity;
            void Consider(float x,float y,float z,float priority)
            {
                var point=new Vector3(x,y,z);
                bool free=Fits(point,size,modules);
                float score=priority+(free?0:1000);
                if(score>=best)return;
                best=score;
                found=free;
                placed.position=point;
            }

            switch(info.Surface)
            {
                case Mount.Roof:
                    for(int z=0;z<plot.DepthCells;z++)
                        for(int x=0;x<plot.WidthCells;x++)
                        {
                            if(!plot.ContainsCell(x,z))continue;
                            float localX=(x+.5f)*grid-w*.5f,localZ=(z+.5f)*grid-d*.5f;
                            Consider(localX,top+size.y*.24f,localZ,(localX*localX+localZ*localZ)*.1f+(float)(random?.NextDouble()??0)*4);
                        }
                    break;
                case Mount.Entry:
                    float y=kind==K.Marquee?5.72f:3+size.y*.5f;
                    Consider(entrance,y,d*.5f+size.z*.32f,0);
                    break;
                case Mount.Facade:
                    for(int x=0;x<plot.WidthCells;x++)
                    {
                        if(x==entranceColumn||!plot.ContainsCell(x,plot.DepthCells-1))continue;
                        float localX=(x+.5f)*grid-w*.5f;
                        Consider(localX,kind==K.WindowShutters?4.72f:3+size.y*.51f,d*.5f+size.z*.47f,
                            Mathf.Abs(localX-entrance)*.20f+(float)(random?.NextDouble()??0)*2);
                    }
                    break;
                default:
                    for(int i=0;i<8;i++)
                    {
                        float sign=i%2==0?1:-1;
                        if(info.Surface==Mount.Yard)
                            Consider(sign*(w*.56f+size.x*.5f+.6f),3+size.y*.5f,d*.39f-i/2*(size.z+1.0f),i);
                        else
                        {
                            float x=kind==K.AccessibleRamp||kind==K.GardenGate?entrance:entrance+sign*(2.65f+i/2*1.5f);
                            Consider(x,3+size.y*.5f,d*.5f+size.z*.5f+.25f+i/2*.9f,i);
                        }
                    }
                    break;
            }
            if(float.IsPositiveInfinity(best))Consider(entrance,3+size.y*.5f,d*.5f+size.z,0);
            part=placed;
            return found;
        }
    }
}
