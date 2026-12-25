using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using MassiveArmy.Planetary;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace MassiveArmy.EditorTools
{
    public static class PlanetStampCacheValidation
    {
        [Serializable]sealed class Report{public string status="PASS",error="";public List<string> checks=new List<string>();}
        [MenuItem("Massive Army/Planetary/Validate Stamp Cache Reload")]
        public static void Run()
        {
            var report=new Report();PlanetStampLibrary library=null;
            void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);report.checks.Add(message);}
            try{
                library=UnityEngine.Object.Instantiate(PlanetStampLibrary.Shared);
                var cache=typeof(PlanetStampLibrary).GetField("heights",BindingFlags.Instance|BindingFlags.NonPublic);
                Check(cache.IsDefined(typeof(NonSerializedAttribute),false),"Height cache is excluded from editor hot-reload serialization");
                var points=new[]{Vector3.up,Vector3.down,Vector3.right,new Vector3(.3f,.4f,.5f).normalized};var expected=new float[points.Length];
                for(int i=0;i<points.Length;i++)expected[i]=library.Height(points[i],73129);
                foreach(int length in new[]{0,1,PlanetStampLibrary.Resolution*PlanetStampLibrary.Resolution-1}){
                    cache.SetValue(library,new ushort[length]);
                    for(int i=0;i<points.Length;i++)Check(library.Height(points[i],73129)==expected[i],"Invalid cache length "+length+" reloads the original terrain at sample "+i);
                    Check(((ushort[])cache.GetValue(library)).Length==PlanetStampLibrary.Resolution*PlanetStampLibrary.Resolution*library.Count,"Recovered cache contains every stamp slice");
                }
                var retained=cache.GetValue(library);library.Height(points[0],73129);Check(ReferenceEquals(retained,cache.GetValue(library)),"Valid terrain cache is reused without per-query allocation");
            }catch(Exception e){report.status="FAIL";report.error=e.ToString();throw;}
            finally{if(library!=null)UnityEngine.Object.DestroyImmediate(library);Directory.CreateDirectory("TestResults/Planetary/StampCache");File.WriteAllText("TestResults/Planetary/StampCache/validation.json",JsonUtility.ToJson(report,true));}
            Debug.Log("Planet stamp cache reload validation PASS");
        }

        [MenuItem("Massive Army/Planetary/Validate Plate Terrain")]
        public static void RunPlateTerrain()
        {
            var definition=UnityEngine.Object.Instantiate(Resources.Load<PlanetDefinition>("MassiveArmy/Planets/DefaultPlanet"));
            var compute=UnityEngine.Object.Instantiate(Resources.Load<ComputeShader>("MassiveArmy/PlanetTerrainValidation"));
            var baseline=UnityEngine.Object.Instantiate(definition);
            try{
                var directions=new Vector4[4096];
                for(int i=0;i<directions.Length;i++){
                    float y=1-2*(i+.5f)/directions.Length,angle=i*2.39996323f,r=Mathf.Sqrt(1-y*y);
                    directions[i]=new Vector4(r*Mathf.Cos(angle),y,r*Mathf.Sin(angle),0);
                }
                definition.terrainGeneration=PlanetDefinition.PlateTerrainVersion;
                baseline.terrainGeneration=definition.terrainGeneration;
                baseline.stampTerrain=false;
                var surface=new PlanetSurface(definition);
                foreach(float radius in new[]{PlanetDefinition.TargetRadius,PlanetDefinition.TargetRadius*100})
                foreach(int seed in new[]{1,42,73129}){
                    definition.radius=radius;
                    definition.terrainSeed=seed;
                    baseline.radius=radius;
                    baseline.terrainSeed=seed;
                    var spawn=PlanetStartingRegion.Select(definition,new Vector3(1,.12f,1.3f));
                    if(!PlanetStartingRegion.ConnectedPlain(definition,spawn))throw new InvalidOperationException("Starting region is not a dry plain for seed "+seed);
                    if(seed==73129&&radius==PlanetDefinition.TargetRadius*100){
                        if(!PlanetStartingRegion.TryVisibleStart(definition,new Vector3(1,.12f,1.3f),out var foothill,out var summit))
                            throw new InvalidOperationException("The production seed has no surveyed start with a visible summit");
                        Debug.Log($"Production starting summit: {Vector3.Angle(foothill,summit)*Mathf.Deg2Rad*radius/1000:F1} km away, {surface.SampleHeight(summit)-surface.SampleHeight(foothill):F0} m above spawn.");
                    }
                    int lowlands=0,mountains=0,steepLowlands=0;
                    foreach(var direction in directions){
                        Vector3 d=((Vector3)direction).normalized;
                        float h=surface.SampleHeight(d);
                        var p=d.normalized;
                        float expected=PlanetTerrainEdits.BaseHeight(baseline,p)+definition.terrainHeight*PlanetStampLibrary.Shared.Height(p,definition)*1.42f;
                        if(Mathf.Abs(expected-h)>.02f)
                            throw new InvalidOperationException("Unexpected elevation outside the continent and stamp profiles");
                        if(h<=definition.oceanHeight)continue;
                        float belt=PlanetTerrainEdits.MountainWeight(definition,d);
                        if(belt<.1f)lowlands++;
                        else if(h>definition.oceanHeight+definition.terrainHeight*.42f)mountains++;
                        var tangent=Vector3.Cross(Mathf.Abs(d.y)>.95f?Vector3.right:Vector3.up,d).normalized;
                        float next=surface.SampleHeight((d+tangent*(25/definition.radius)).normalized);
                        float grade=Mathf.Abs(next-h)/25;
                        if(grade>.25f&&belt<.1f)steepLowlands++;
                    }
                    if(lowlands==0||mountains==0||steepLowlands*100>lowlands)
                        throw new InvalidOperationException($"Expected dry lowlands and stamp ranges for seed {seed}, radius {radius}: {lowlands} plain and {mountains} mountain samples, {steepLowlands} steep lowland samples.");
                    Debug.Log($"Plate seed {seed}, radius {radius}: {lowlands} lowland samples, {steepLowlands} steep lowland samples, {mountains} high mountain samples.");
                    CheckAuthoredStamps(definition,surface);
                }
                var placementProbes=new List<Vector4>(directions);
                foreach(var stamp in PlanetStampLibrary.Shared.AuthoredStampSites(definition)){
                    float scale=stamp.slice>=14?1:Mathf.Max(1,definition.radius/PlanetDefinition.TargetRadius*PlanetStampLibrary.SummitProjection(definition.terrainGeneration));
                    placementProbes.Add(stamp.centre);
                    placementProbes.Add((stamp.centre+(stamp.right*.17f-stamp.up*.08f)/scale).normalized);
                }
                directions=placementProbes.ToArray();
                using var input=new GraphicsBuffer(GraphicsBuffer.Target.Structured,directions.Length,16);
                using var output=new GraphicsBuffer(GraphicsBuffer.Target.Structured,directions.Length,16);
                input.SetData(directions);
                PlanetDevelopment.BindSurface(compute,definition);
                int kernel=compute.FindKernel("Sample");
                compute.SetInt("_SampleCount",directions.Length);
                compute.SetBuffer(kernel,"_Directions",input);
                compute.SetBuffer(kernel,"_Samples",output);
                compute.Dispatch(kernel,(directions.Length+127)/128,1,1);
                var samples=new Vector4[directions.Length];
                output.GetData(samples);
                float error=0;
                for(int i=0;i<directions.Length;i++)error=Mathf.Max(error,Mathf.Abs(samples[i].x-surface.SampleHeight((Vector3)directions[i])));
                if(error>1.2f)throw new InvalidOperationException("CPU and GPU terrain differ by up to "+error+" metres at production scale");
                using var previews=new PlanetDistantTerrain(foreground:true);
                if(PlanetDistantTerrain.ForegroundColourBlend(definition.radius,definition)<=0||
                    PlanetDistantTerrain.ForegroundColourBlend(definition.radius,definition)>=1)
                    throw new InvalidOperationException("The satellite texture must blend with ground materials at surface altitude");
                var preview=previews.Get(definition);
                var readback=AsyncGPUReadback.Request(preview.Colour,0);
                readback.WaitForCompletion();
                if(readback.hasError)throw new InvalidOperationException("Satellite colour map readback failed");
                var colours=readback.GetData<Color32>();
                bool land=false,water=false;
                for(int i=0;i<colours.Length&&(!land||!water);i++){
                    land|=colours[i].a==255&&(colours[i].r>0||colours[i].g>0);
                    water|=colours[i].a==0&&colours[i].b>0;
                }
                if(!land||!water||preview.Colour.width!=1026||preview.Colour.mipmapCount<2)
                    throw new InvalidOperationException("Satellite colour map lacks detailed land, water or mip levels");
                var close=previews.BakeCloseColour(preview,32);
                if(close!=preview.Colour)throw new InvalidOperationException("An unfinished close-orbit atlas replaced the satellite texture");
                for(int row=32;row<2050;row+=64)close=previews.BakeCloseColour(preview,64);
                if(close.width!=2050||close.mipmapCount<2)
                    throw new InvalidOperationException("Close orbit did not receive a 2048-pixel-per-face atlas");
                var closeReadback=AsyncGPUReadback.Request(close,0,0,1,2049,1,5,1);
                closeReadback.WaitForCompletion();
                if(closeReadback.hasError)throw new InvalidOperationException("Close-orbit texture readback failed");
                Debug.Log("Close-orbit colour validation PASS. 2048 samples per face with progressively baked mips.");
                using(var tiles=new PlanetSatelliteTiles()){
                    const int grid=PlanetSatelliteTiles.Grid, edge=PlanetSatelliteTiles.Extent;
                    var west=new PlanetNavCoordinate(definition.bodyId,CubeFace.PositiveX,grid/2-1,grid/2);
                    var east=CubeSphere.Neighbour(west,1,0,grid);
                    tiles.Begin(preview,0);
                    int left=tiles.Request(west),right=tiles.Request(east);
                    if(left<0||right<0||tiles.Request(CubeSphere.Neighbour(east,1,0,grid))>=0||
                        grid*PlanetSatelliteTiles.TileSize<8192||tiles.Texture.volumeDepth!=PlanetSatelliteTiles.Capacity)
                        throw new InvalidOperationException("The 8192 satellite tile cache is missing pages or exceeding its bake budget");
                    var a=AsyncGPUReadback.Request(tiles.Texture,0,edge-2,2,50,1,left,1);
                    var b=AsyncGPUReadback.Request(tiles.Texture,0,0,2,50,1,right,1);
                    a.WaitForCompletion();b.WaitForCompletion();
                    if(a.hasError||b.hasError||!a.GetData<Color32>()[0].Equals(b.GetData<Color32>()[0])||
                        !a.GetData<Color32>()[1].Equals(b.GetData<Color32>()[1]))
                        throw new InvalidOperationException("Adjacent 8192 satellite pages disagree at the shared gutter");
                    Debug.Log("Satellite detail validation PASS. 8192 pixels per cube face, with matching page gutters.");
                    tiles.Begin(preview,1);
                    var near=new PlanetNavCoordinate(definition.bodyId,CubeFace.PositiveX,grid,grid);
                    int slot=tiles.Request(near,near:true);
                    if(slot<0||slot==left||slot==right||PlanetSatelliteTiles.NearGrid*PlanetSatelliteTiles.TileSize!=16384)
                        throw new InvalidOperationException("The near tier must have distinct pages at 16384 pixels per face");
                    var nearPixel=AsyncGPUReadback.Request(tiles.Texture,0,40,1,40,1,slot,1);
                    nearPixel.WaitForCompletion();
                    if(nearPixel.hasError||nearPixel.GetData<Color32>()[0].Equals(default(Color32)))
                        throw new InvalidOperationException("The near satellite page contains no baked colour");
                    Debug.Log("Near satellite detail validation PASS. 16384 pixels per face in the bounded tile cache.");
                }
                int warmLowlands=0;
                foreach(var point in directions){
                    Vector3 d=((Vector3)point).normalized;
                    float h=surface.SampleHeight(d);
                    if(Mathf.Abs(d.y)>.5f||h<definition.oceanHeight+1||h>definition.oceanHeight+900)continue;
                    warmLowlands++;
                    if(surface.SampleBiome(d)==Biome.Glacier)
                        throw new InvalidOperationException("A warm lowland became a glacier");
                }
                if(warmLowlands==0)throw new InvalidOperationException("No warm lowlands in the snow-line regression fixture");
                if(definition.AtmosphereCeiling<definition.ReliefBound*8||!definition.BreathableAt(definition.ReliefBound))
                    throw new InvalidOperationException("The atmosphere loses its dense layer below a terrain summit");
                Debug.Log($"Dense atmosphere covers the {definition.ReliefBound:F0} m terrain bound under a {definition.AtmosphereCeiling:F0} m shell.");
                baseline.terrainGeneration=PlanetDefinition.TallStampTerrainVersion;
                baseline.stampTerrain=true;
                int previousCount=0,rangeCount=0;
                foreach(var stamp in PlanetStampLibrary.Shared.AuthoredStampSites(baseline))if(stamp.slice<14)previousCount++;
                foreach(var stamp in PlanetStampLibrary.Shared.AuthoredStampSites(definition))if(stamp.slice<14)rangeCount++;
                if(rangeCount<previousCount*1.2)throw new InvalidOperationException("Mountain belts lack added authored stamps");
                Debug.Log($"Default seed mountain stamps increased from {previousCount} to {rangeCount}.");
                PlanetStreamingValidation.ValidateLodTransitions(definition);
                baseline.terrainGeneration=PlanetDefinition.PlateTerrainVersion;
                baseline.hasAtmosphere=false;
                baseline.oceanHeight=-baseline.terrainHeight*5;
                PlanetDevelopment.BindSurface(compute,baseline);
                compute.Dispatch(kernel,(directions.Length+127)/128,1,1);
                output.GetData(samples);
                float moonError=0,deepest=0;
                for(int i=0;i<directions.Length;i++){
                    float height=PlanetTerrainEdits.BaseHeight(baseline,(Vector3)directions[i]);
                    moonError=Mathf.Max(moonError,Mathf.Abs(samples[i].x-height));
                    deepest=Mathf.Min(deepest,height);
                }
                using var moonPreviews=new PlanetDistantTerrain();
                var moonReadback=AsyncGPUReadback.Request(moonPreviews.Get(baseline).Colour,0);
                moonReadback.WaitForCompletion();
                if(moonReadback.hasError||moonError>1.2f||deepest>-baseline.terrainHeight||baseline.AtmosphereCeiling!=0)
                    throw new InvalidOperationException($"Airless crater bake mismatch: error {moonError:F3} m, lowest sample {deepest:F0} m");
                foreach(var pixel in moonReadback.GetData<Color32>())if(pixel.a!=255)
                    throw new InvalidOperationException("An airless planet's texture contains ocean");
                Debug.Log($"Airless crater terrain PASS. Lowest sample {deepest:F0} m. Maximum CPU/GPU error {moonError:F3} m.");
                Debug.Log($"Plate terrain validation PASS. Maximum CPU/GPU height error {error:F4} m.");
            }finally{
                UnityEngine.Object.DestroyImmediate(compute);
                UnityEngine.Object.DestroyImmediate(definition);
                UnityEngine.Object.DestroyImmediate(baseline);
            }
        }

        static void CheckAuthoredStamps(PlanetDefinition definition,PlanetSurface surface)
        {
            var library=PlanetStampLibrary.Shared;
            int mountains=0,volcanoes=0;
            float strongest=0,strongestMountain=0,steepestMountain=0;
            Vector3 volcano=default;
            foreach(var stamp in library.AuthoredStampSites(definition)){
                bool volcanic=stamp.slice>=14;
                float scale=volcanic?1:Mathf.Max(1,definition.radius/PlanetDefinition.TargetRadius*PlanetStampLibrary.SummitProjection(definition.terrainGeneration));
                float contribution=0,grade=0;
                var tangent=stamp.right.normalized*(25/definition.radius);
                for(int y=-2;y<=2;y++)for(int x=-2;x<=2;x++){
                    var d=(stamp.centre+(stamp.right*x+stamp.up*y)*(.12f/scale)).normalized;
                    float height=surface.SampleHeight(d);
                    if(height<=definition.oceanHeight+100)continue;
                    contribution=Mathf.Max(contribution,library.Height(d,definition));
                    grade=Mathf.Max(grade,Mathf.Abs(surface.SampleHeight((d+tangent).normalized)-height)/25);
                }
                if(contribution<.28f)continue;
                if(!volcanic){
                    mountains++;
                    strongestMountain=Mathf.Max(strongestMountain,contribution);
                    steepestMountain=Mathf.Max(steepestMountain,grade);
                    continue;
                }
                volcanoes++;
                if(contribution>strongest){strongest=contribution;volcano=stamp.centre;}
            }
            if(mountains==0||volcanoes==0)throw new InvalidOperationException($"Authored stamps are buried for seed {definition.terrainSeed}, radius {definition.radius}: {mountains} mountain and {volcanoes} volcano sites above water.");
            if(steepestMountain<.25f)throw new InvalidOperationException($"Mountain stamps lack steep slopes for seed {definition.terrainSeed}, radius {definition.radius}: max grade {steepestMountain:F2}.");
            float peakUplift=strongestMountain*1.42f*definition.terrainHeight;
            float volcanoUplift=strongest*1.42f*definition.terrainHeight;
            if(definition.terrainSeed==73129&&definition.radius==PlanetDefinition.TargetRadius*100&&(peakUplift<14800||volcanoUplift<7300))
                throw new InvalidOperationException($"Production stamp uplift is too low: mountain {peakUplift:F0} m, volcano {volcanoUplift:F0} m.");
            float latitude=Mathf.Asin(volcano.y)*Mathf.Rad2Deg;
            float longitude=Mathf.Atan2(volcano.z,volcano.x)*Mathf.Rad2Deg;
            Debug.Log($"Authored stamps seed {definition.terrainSeed}, radius {definition.radius}: {mountains} exposed mountain sites and {volcanoes} exposed volcano sites, {peakUplift:F0} m mountain uplift and {volcanoUplift:F0} m volcanic uplift. Strongest volcano at lat {latitude:F2}, lon {longitude:F2}.");
        }
    }
}
