using System;
using System.Threading;
using UnityEngine;

namespace MassiveArmy.Planetary
{
    // One filtered orbital layer. Longitude wrapping is independent of terrain face and LOD.
    // R = urban footprint, G = road, B = night lighting, A = developed density.
    internal static class SurvivalInfrastructureMask
    {
        internal static Color32[] Build(SurvivalSettlementTerrain terrain, SurvivalSettlementSettings settings,
            SurvivalSettlementAtlas atlas, SurvivalTransportGraph graph, CancellationToken token)
        {
            int width = settings.maskResolution*2, height = settings.maskResolution;
            var pixels = new Color32[width*height];
            foreach (var route in graph.Routes)
            {
                token.ThrowIfCancellationRequested();
                byte intensity = route.Class == SurvivalRouteClass.Motorway ? (byte)125 : route.Class == SurvivalRouteClass.Arterial ? (byte)80 : route.Class == SurvivalRouteClass.Rural ? (byte)26 : (byte)48;
                for (int i = 0; i < route.WaterSegments.Length; i++)
                {
                    if (route.WaterSegments[i]||route.Tunnel(i).HasValue) continue;
                    var points = route.Directions;
                    var curve = new SurvivalRoadCurve(points[Math.Max(0,i-1)],points[i],points[i+1],points[Math.Min(points.Length-1,i+2)]);
                    int steps = Math.Max(1,(int)Math.Ceiling(curve.SpeedBound*height));
                    var previous = SurvivalSettlementMap.Uv(points[i]);
                    for (int j = 1; j <= steps; j++)
                    {
                        var next = SurvivalSettlementMap.Uv(curve.Evaluate((double)j/steps).Float);
                        SurvivalSettlementMap.Line(pixels,width,height,previous,next,new Color32(0,intensity,(byte)(intensity*.75f),0));
                        previous = next;
                    }
                }
            }
            foreach (var site in atlas.Sites)
            {
                token.ThrowIfCancellationRequested();
                Vector2 uv = SurvivalSettlementMap.Uv(site.Direction);
                float latitude = Mathf.Asin(Mathf.Clamp(site.Direction.y,-1,1));
                float footprint = site.Radius/terrain.Radius;
                // Preserve the integrated footprint as it becomes sub-texel. A separate
                // small emissive floor allows navigators to distinguish a major city at night.
                float latRadius = Mathf.Max(.85f,footprint*height/Mathf.PI);
                float lonRadius = Mathf.Min(width*.5f,latRadius/Mathf.Max(.02f,Mathf.Cos(latitude)));
                float strength = Mathf.Clamp01(Mathf.Log10(1f+site.Population)/6f);
                int centreX = Mathf.FloorToInt(uv.x*width), centreY = Mathf.Clamp((int)(uv.y*height),0,height-1);
                for (int y = Math.Max(0,centreY-(int)Math.Ceiling(latRadius)); y <= Math.Min(height-1,centreY+(int)Math.Ceiling(latRadius)); y++)
                    for (int x = centreX-(int)Math.Ceiling(lonRadius); x <= centreX+(int)Math.Ceiling(lonRadius); x++)
                    {
                        float dx = (x-centreX)/lonRadius, dy = (y-centreY)/latRadius;
                        float falloff = 1-dx*dx-dy*dy;
                        if (falloff <= 0) continue;
                        int at = y*width+(x%width+width)%width;
                        var pixel = pixels[at];
                        pixel.r = Math.Max(pixel.r,(byte)(180*falloff*strength));
                        pixel.b = Math.Max(pixel.b,(byte)(255*falloff*strength));
                        pixel.a = Math.Max(pixel.a,(byte)(255*falloff*site.Development));
                        pixels[at]=pixel;
                    }
            }
            return pixels;
        }

        internal static Texture2D Upload(Color32[] pixels,int resolution)
        {
            var texture = new Texture2D(resolution*2,resolution,TextureFormat.RGBA32,true,true)
            { name = "Orbital settlement footprints", filterMode = FilterMode.Trilinear, wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp };
            texture.SetPixels32(pixels);
            texture.Apply(true,true);
            return texture;
        }
    }
}
