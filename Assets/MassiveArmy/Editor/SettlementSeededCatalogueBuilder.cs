using System;
using MassiveArmy.Planetary;
using UnityEditor;
using UnityEngine;

namespace MassiveArmy.EditorTools
{
    public static class SettlementSeededCatalogueBuilder
    {
        const string Parent="Assets/MassiveArmy/Resources/MassiveArmy";
        const string Folder=Parent+"/SettlementBuildings";
        public const string Path=Folder+"/SeededDesigns.asset";

        public static int Create()
        {
            if(AssetDatabase.LoadAssetAtPath<SettlementSeededCatalogue>(Path)!=null)
                throw new InvalidOperationException("A versioned building catalogue already exists at "+Path);
            if(!AssetDatabase.IsValidFolder(Folder))AssetDatabase.CreateFolder(Parent,"SettlementBuildings");
            var catalogue=ScriptableObject.CreateInstance<SettlementSeededCatalogue>();
            var uses=(SettlementBuildingUse[])Enum.GetValues(typeof(SettlementBuildingUse));
            var designs=new SettlementBuildingDesign[uses.Length*SettlementSeededCatalogue.VariantsPerType];
            AssetDatabase.CreateAsset(catalogue,Path);
            try
            {
                AssetDatabase.StartAssetEditing();
                try
                {
                    int i=0;
                    foreach(var use in uses)
                        for(int variant=0;variant<SettlementSeededCatalogue.VariantsPerType;variant++)
                        {
                            int seed=600000+((int)use+1)*10100+variant*173;
                            var design=ScriptableObject.CreateInstance<SettlementBuildingDesign>();
                            design.Generate(use,seed);
                            design.name=ObjectNames.NicifyVariableName(use.ToString())+" "+(variant+1)+" (seed "+seed+")";
                            AssetDatabase.AddObjectToAsset(design,catalogue);
                            designs[i++]=design;
                        }
                    catalogue.designs=designs;
                    EditorUtility.SetDirty(catalogue);
                }
                finally { AssetDatabase.StopAssetEditing(); }
                AssetDatabase.SaveAssets();
                AssetDatabase.ImportAsset(Path);
                return designs.Length;
            }
            catch
            {
                AssetDatabase.DeleteAsset(Path);
                throw;
            }
        }
    }
}
