using System;
using System.Threading;
using UnityEngine;

namespace MassiveArmy.Planetary
{
    internal static class SurvivalSettlementMap
    {
        internal static Vector2 Uv(Vector3 direction)
        {
            return new Vector2(.5f + Mathf.Atan2(direction.z,direction.x) / (Mathf.PI * 2),
                .5f + Mathf.Asin(Mathf.Clamp(direction.y,-1,1)) / Mathf.PI);
        }

        internal static Color32[] Raster(SurvivalSettlementAtlas atlas, SurvivalTransportGraph graph, int width, int height, CancellationToken token)
        {
            var pixels = new Color32[width*height];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    bool graticule = x % (width/8) == 0 || y % (height/4) == 0;
                    pixels[y*width+x] = graticule ? new Color32(45,73,80,255) : new Color32(19,34,40,255);
                }
            DrawRoutes(pixels,graph,width,height,token);
            DrawSites(pixels,atlas,width,height);
            return pixels;
        }


        internal static void DrawRoutes(Color32[] pixels, SurvivalTransportGraph graph, int width, int height, CancellationToken token)
        {
            foreach (var route in graph.Routes)
            {
                token.ThrowIfCancellationRequested();
                for (int i = 0; i < route.WaterSegments.Length; i++)
                {
                    var colour = route.IsRail ? new Color32(224,183,111,255) :
                        route.WaterSegments[i] ? new Color32(52,102,134,255) : new Color32(113,139,119,255);
                    var a = route.Directions[i]; var b = route.Directions[i+1];
                    int samples = Math.Max(1,Mathf.CeilToInt(CubeSphere.ArcDistance(a,b,1)*height));
                    Vector2 previous = Uv(a);
                    for (int j = 1; j <= samples; j++)
                    {
                        Vector2 next = Uv(SurvivalTransportGraph.OnArc(a,b,(float)j/samples));
                        Line(pixels,width,height,previous,next,colour);
                        previous = next;
                    }
                }
            }
        }

        // Unwrap each short segment before rasterising across the longitude seam.
        internal static void Line(Color32[] pixels, int width, int height, Vector2 a, Vector2 b, Color32 colour)
        {
            float dx = b.x - a.x;
            if (dx > .5f) dx -= 1;
            if (dx < -.5f) dx += 1;
            float dy = b.y - a.y;
            int count = Math.Max(1,Mathf.CeilToInt(Math.Max(Mathf.Abs(dx)*width,Mathf.Abs(dy)*height)));
            for (int i = 0; i <= count; i++)
            {
                float t = (float)i/count;
                int x = Mathf.FloorToInt((a.x + dx*t)*width);
                int y = Mathf.Clamp((int)((a.y + dy*t)*height),0,height-1);
                pixels[y*width + (x%width + width)%width] = colour;
            }
        }

        internal static void DrawSites(Color32[] pixels, SurvivalSettlementAtlas atlas, int width, int height)
        {
            foreach (var site in atlas.Sites)
            {
                var uv = Uv(site.Direction);
                int x = Mathf.FloorToInt(uv.x*width), y = Mathf.Clamp((int)(uv.y*height),0,height-1);
                int r = site.Population >= 50000 ? 2 : site.Population >= 1000 ? 1 : 0;
                for (int dy = -r; dy <= r; dy++)
                    for (int dx = -r; dx <= r; dx++)
                        if (dx*dx+dy*dy <= r*r && y+dy >= 0 && y+dy < height)
                            pixels[(y+dy)*width + (x+dx+width)%width] = new Color32(250,195,104,255);
            }
        }
    }
}
