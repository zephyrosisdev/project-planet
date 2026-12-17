using System;
using System.Collections.Generic;
using UnityEngine;

namespace MassiveArmy.Planetary
{
    public sealed class SettlementSeededCatalogue : ScriptableObject
    {
        public const string Resource = "MassiveArmy/SettlementBuildings/SeededDesigns";
        public const int VariantsPerType = 5;
        public SettlementBuildingDesign[] designs = Array.Empty<SettlementBuildingDesign>();

        internal sealed class Variant
        {
            internal readonly int Id, Width, Depth, Style;
            internal readonly SettlementBuildingUse Use, Architecture;
            internal readonly SettlementFootprint Footprint;
            internal readonly SettlementYard Yard;
            internal readonly SettlementRoof Roof;
            internal readonly float Pitch;
            internal readonly bool Upper;
            internal readonly SettlementDesignModule[] Modules;

            internal Variant(int id,SettlementBuildingDesign design)
            {
                Id=id; Use=design.use; Architecture=SettlementBuildingCatalog.For(Use).Architecture;
                Width=design.width; Depth=design.depth; Style=design.style; Footprint=design.footprint;
                Yard=design.yard; Roof=design.roof; Pitch=design.roofPitch; Upper=design.upperStorey;
                Modules=design.modules.ToArray();
            }
        }

        internal sealed class Snapshot
        {
            readonly Variant[][] districts;
            readonly Variant[] suburban, urban;
            readonly Variant[] variants;

            internal Snapshot(SettlementSeededCatalogue catalogue)
            {
                int types=Enum.GetValues(typeof(SettlementBuildingUse)).Length;
                if(catalogue.designs.Length!=types*VariantsPerType)throw new InvalidOperationException("Incomplete settlement building catalogue");
                variants=new Variant[catalogue.designs.Length];
                var groups=new List<Variant>[Enum.GetValues(typeof(SettlementBuildingGroup)).Length];
                for(int i=0;i<groups.Length;i++)groups[i]=new List<Variant>();
                var suburbs=new List<Variant>();var cities=new List<Variant>();
                var seeds=new HashSet<int>();
                for(int i=0;i<catalogue.designs.Length;i++)
                {
                    var design=catalogue.designs[i];
                    if(design==null||(int)design.use!=i/VariantsPerType||!seeds.Add(design.seed))
                        throw new InvalidOperationException("Invalid or duplicated settlement variant at index "+i);
                    var variant=new Variant(i+1,design);
                    variants[i]=variant;
                    var group=SettlementBuildingCatalog.GroupOf(variant.Use);
                    groups[(int)group].Add(variant);
                    if(group!=SettlementBuildingGroup.Residential)continue;
                    if(variant.Use is SettlementBuildingUse.SuburbanHouse or
                        SettlementBuildingUse.Bungalow or SettlementBuildingUse.Villa or SettlementBuildingUse.Duplex)
                        suburbs.Add(variant);
                    else cities.Add(variant);
                }
                districts=Array.ConvertAll(groups,list=>list.ToArray());
                suburban=suburbs.ToArray();urban=cities.ToArray();
            }

            internal Variant Pick(SettlementBuildingUse use,double value)=>
                variants[(int)use*VariantsPerType+(int)(value*VariantsPerType)];

            internal Variant Pick(SurvivalDistrict zone,bool dense,double value)
            {
                var group=zone switch
                {
                    SurvivalDistrict.Residential=>dense?urban:suburban,
                    SurvivalDistrict.Commercial=>districts[(int)SettlementBuildingGroup.Commercial],
                    SurvivalDistrict.Industrial=>districts[(int)SettlementBuildingGroup.Industrial],
                    SurvivalDistrict.Agriculture=>districts[(int)SettlementBuildingGroup.Agricultural],
                    SurvivalDistrict.OilAndGas=>districts[(int)SettlementBuildingGroup.Energy],
                    SurvivalDistrict.Civic=>districts[(int)SettlementBuildingGroup.Civic],
                    _=>districts[(int)SettlementBuildingGroup.Research]
                };
                return group[(int)(value*group.Length)];
            }
        }

        static Snapshot cache;
        internal static Snapshot Capture()
        {
            if(cache!=null)return cache;
            var library=Resources.Load<SettlementSeededCatalogue>(Resource);
            if(library==null)throw new InvalidOperationException("The seeded settlement building catalogue is missing");
            return cache=new Snapshot(library);
        }
    }
}
