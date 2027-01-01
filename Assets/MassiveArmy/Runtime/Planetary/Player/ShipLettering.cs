using System;
using System.Collections.Generic;
using UnityEngine;

namespace MassiveArmy.Planetary
{
    /// <summary>Lettering for the ship's world-space screens. The font is turned into one distance field, so
    /// it stays sharp from arm's length and across the deck. Sizes are cap heights in metres.</summary>
    internal static class ShipLettering
    {
        internal readonly struct Glyph
        {
            internal readonly Rect uv, box;
            internal readonly float advance;
            internal Glyph(Rect uv, Rect box, float advance) { this.uv = uv; this.box = box; this.advance = advance; }
        }

        const string Characters = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789 .,:;-+/%()[]<>!?'\"&#=*_\u00b0\u00b7\u2014";
        const int Source = 96, Shrink = 2, Spread = 4, Size = 512;
        /// <summary>Glyph coordinates are stored past one, which is how the shader tells lettering from plain plates.</summary>
        internal const float GlyphPage = 2;
        static readonly Dictionary<char, Glyph> glyphs = new Dictionary<char, Glyph>();
        static Texture2D atlas;

        internal static Texture2D Atlas { get { if (atlas == null) Build(); return atlas; } }

        internal static bool TryGet(char character, out Glyph glyph)
        {
            if (atlas == null) Build();
            return glyphs.TryGetValue(char.ToUpperInvariant(character), out glyph);
        }

        internal static string Plain(string text) => (text ?? "").Replace('\u2192', '-').ToUpperInvariant();
        /// <summary>Two centred lines, the second smaller and green, in metres and facing -z.</summary>
        internal static void NameTag(Mesh mesh, string text)
        {
            var geometry = new ModularGeometry(); var lines = text.Split('\n');
            for (int n = 0; n < lines.Length; n++)
            {
                float size = n == 0 ? .17f : .12f, left = -Measure(lines[n], size) / 2, foot = n == 0 ? 0 : -.16f;
                var colour = n == 0 ? new Color(.95f, .9f, .8f) : new Color(.3f, .9f, .6f);
                foreach (char character in lines[n])
                {
                    if (!TryGet(character, out var glyph)) continue;
                    if (glyph.box.width > 0)
                    {
                        float x0 = left + glyph.box.xMin * size, x1 = left + glyph.box.xMax * size, y0 = foot + glyph.box.yMin * size, y1 = foot + glyph.box.yMax * size;
                        var page = glyph.uv; page.x += GlyphPage;
                        geometry.Glyph(new Vector3(x0, y1), new Vector3(x1, y1), new Vector3(x1, y0), new Vector3(x0, y0), page, colour);
                    }
                    left += glyph.advance * size;
                }
            }
            geometry.BuildInto(mesh);
        }
        internal static float Measure(string text, float size)
        {
            float width = 0;
            foreach (char character in text) if (TryGet(character, out var glyph)) width += glyph.advance;
            return width * size;
        }

        static void Build()
        {
            glyphs.Clear();
            var font = Resources.Load<Font>("MassiveArmy/UI/Fonts/Rajdhani-SemiBold");
            font.RequestCharactersInTexture(Characters, Source);
            var sheet = font.material.mainTexture;
            int width = sheet.width, height = sheet.height;
            var target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var active = RenderTexture.active;
            Graphics.Blit(sheet, target);
            RenderTexture.active = target;
            var copy = new Texture2D(width, height, TextureFormat.RGBA32, false, true);
            copy.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            RenderTexture.active = active;
            RenderTexture.ReleaseTemporary(target);
            var ink = copy.GetPixels32();
            ArmyLifetime.Destroy(copy);

            font.GetCharacterInfo('H', out var capital, Source);
            float cap = Mathf.Max(1, capital.maxY), digit = 0;
            for (char c = '0'; c <= '9'; c++) if (font.GetCharacterInfo(c, out var info, Source)) digit = Mathf.Max(digit, info.advance);
            var field = new byte[Size * Size];
            int x = 0, y = 0, row = 0;
            foreach (char character in Characters)
            {
                if (!font.GetCharacterInfo(character, out var info, Source)) continue;
                // Figures share one width so a changing reading does not shuffle about.
                bool figure = character >= '0' && character <= '9';
                float advance = figure ? digit : info.advance, nudge = figure ? (digit - info.advance) * .5f : 0;
                if (info.glyphWidth <= 0 || info.glyphHeight <= 0) { glyphs[character] = new Glyph(default, default, advance / cap); continue; }
                int w = (info.glyphWidth + Shrink - 1) / Shrink + Spread * 2, h = (info.glyphHeight + Shrink - 1) / Shrink + Spread * 2;
                if (x + w > Size) { x = 0; y += row; row = 0; }
                if (y + h > Size) throw new InvalidOperationException("The ship lettering atlas is full");
                Trace(info, ink, width, height, field, x, y, w, h);
                glyphs[character] = new Glyph(new Rect((float)x / Size, (float)y / Size, (float)w / Size, (float)h / Size),
                    new Rect((info.minX + nudge - Spread * Shrink) / cap, (info.minY - Spread * Shrink) / cap, (float)w * Shrink / cap, (float)h * Shrink / cap), advance / cap);
                x += w;
                row = Mathf.Max(row, h);
            }
            atlas = new Texture2D(Size, Size, TextureFormat.R8, true, true)
                { name = "Ship lettering", filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp, anisoLevel = 8, hideFlags = HideFlags.DontSave };
            atlas.SetPixelData(field, 0);
            atlas.Apply(true, true);
        }

        static void Trace(CharacterInfo info, Color32[] ink, int width, int height, byte[] field, int left, int bottom, int w, int h)
        {
            int gw = info.glyphWidth, gh = info.glyphHeight;
            var solid = new bool[gw * gh];
            for (int v = 0; v < gh; v++)
                for (int u = 0; u < gw; u++)
                {
                    // The font may pack a glyph on its side, so read through its corners.
                    float s = (u + .5f) / gw, t = (v + .5f) / gh;
                    var at = Vector2.Lerp(Vector2.Lerp(info.uvBottomLeft, info.uvBottomRight, s), Vector2.Lerp(info.uvTopLeft, info.uvTopRight, s), t);
                    int px = Mathf.Clamp((int)(at.x * width), 0, width - 1), py = Mathf.Clamp((int)(at.y * height), 0, height - 1);
                    solid[v * gw + u] = ink[py * width + px].a > 127;
                }
            bool Solid(int u, int v) => u >= 0 && v >= 0 && u < gw && v < gh && solid[v * gw + u];
            const int reach = Spread * Shrink;
            for (int j = 0; j < h; j++)
                for (int i = 0; i < w; i++)
                {
                    int u = (i - Spread) * Shrink, v = (j - Spread) * Shrink;
                    bool inside = Solid(u, v);
                    float nearest = reach;
                    for (int dv = -reach; dv <= reach; dv++)
                        for (int du = -reach; du <= reach; du++)
                            if (Solid(u + du, v + dv) != inside) nearest = Mathf.Min(nearest, Mathf.Sqrt(du * du + dv * dv) - .5f);
                    field[(bottom + j) * Size + left + i] = (byte)Mathf.RoundToInt((.5f + (inside ? nearest : -nearest) / reach * .5f) * 255);
                }
        }
    }
}
