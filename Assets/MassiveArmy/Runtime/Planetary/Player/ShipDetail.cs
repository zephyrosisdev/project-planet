using UnityEngine;

namespace MassiveArmy.Planetary {
    /// <summary>The one tiling surface texture every ship shares, generated on first use so there is no
    /// art file to ship. Red and green hold the paint's surface slope (red also reads as brushing when
    /// stretched), blue the grime, alpha the scratches. Mid grey with no scratches leaves a surface flat.</summary>
    internal static class ShipDetail {
        const int Size = 512;
        static Texture2D texture,coat;

        internal static Texture2D Texture {
            get {
                if (texture == null) texture = Build();
                return texture;
            }
        }

        /// <summary>The same grime and scratches as a colour map, for the doors and ramp, which are
        /// ordinary lit materials rather than the hull shader.</summary>
        internal static Texture2D Coat {
            get {
                if (coat == null) coat = BuildCoat();
                return coat;
            }
        }

        static Texture2D BuildCoat() {
            var pixels = new Color32[Size * Size];
            var random = new System.Random(1986);
            var nicks = new bool[Size * Size];
            for (int line = 0; line < 110; line++) {
                int x = random.Next(Size), y = random.Next(Size), length = random.Next(4, 26);
                float angle = (float)random.NextDouble() * Mathf.PI * 2;
                for (int step = 0; step < length; step++)
                    nicks[(y + Mathf.RoundToInt(Mathf.Sin(angle) * step) + Size) % Size * Size + (x + Mathf.RoundToInt(Mathf.Cos(angle) * step) + Size) % Size] = true;
            }
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++) {
                    float u = x / (float)Size, v = y / (float)Size;
                    float grime = Noise(u, v, 4, 11) * .5f + Noise(u, v, 13, 12) * .3f + Noise(u, v, 67, 13) * .2f;
                    float stain = Mathf.Clamp01((grime - .52f) * 3);
                    float value = .9f + (grime - .5f) * .3f - stain * .22f + (nicks[y * Size + x] ? .1f : 0);
                    pixels[y * Size + x] = new Color32(Byte(value), Byte(value - stain * .03f), Byte(value - stain * .07f), 255);
                }
            var result = new Texture2D(Size, Size, TextureFormat.RGBA32, true, false) {
                name = "Ship door coat", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear,
                anisoLevel = 4, hideFlags = HideFlags.HideAndDontSave };
            result.SetPixels32(pixels);
            result.Apply(true, true);
            return result;
        }

        static float Lattice(int x, int y, int seed) {
            unchecked {
                uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1442695041);
                h = (h ^ (h >> 13)) * 1274126177u;
                return ((h ^ (h >> 16)) & 0xffff) / 65535f;
            }
        }

        // Value noise that wraps every "period" cells, so the texture tiles.
        static float Noise(float u, float v, int period, int seed) {
            float x = u * period, y = v * period;
            int x0 = (int)x, y0 = (int)y, x1 = (x0 + 1) % period, y1 = (y0 + 1) % period;
            float fx = x - x0, fy = y - y0;
            fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy);
            return Mathf.Lerp(Mathf.Lerp(Lattice(x0, y0, seed), Lattice(x1, y0, seed), fx),
                              Mathf.Lerp(Lattice(x0, y1, seed), Lattice(x1, y1, seed), fx), fy);
        }

        static Texture2D Build() {
            var height = new float[Size * Size];
            var grime = new float[Size * Size];
            var scratch = new float[Size * Size];
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++) {
                    float u = x / (float)Size, v = y / (float)Size;
                    int i = y * Size + x;
                    // Sprayed paint: a fine orange peel over shallow warps in the plate.
                    height[i] = Noise(u, v, 128, 1) * .55f + Noise(u, v, 48, 2) * .3f + Noise(u, v, 8, 3) * .15f;
                    grime[i] = Noise(u, v, 5, 4) * .46f + Noise(u, v, 11, 5) * .28f + Noise(u, v, 29, 6) * .17f + Noise(u, v, 97, 7) * .09f;
                }
            var random = new System.Random(1979);
            for (int line = 0; line < 420; line++) {
                float x = (float)random.NextDouble() * Size, y = (float)random.NextDouble() * Size;
                float angle = (float)random.NextDouble() * Mathf.PI * 2, strength = .65f + (float)random.NextDouble() * .35f;
                // Mostly short nicks, a few long drags.
                int length = line % 14 == 0 ? random.Next(60, 180) : random.Next(3, 22);
                float dx = Mathf.Cos(angle), dy = Mathf.Sin(angle);
                for (int step = 0; step < length; step++) {
                    int px = (Mathf.RoundToInt(x + dx * step) % Size + Size) % Size;
                    int py = (Mathf.RoundToInt(y + dy * step) % Size + Size) % Size;
                    float taper = 1 - Mathf.Abs(step / (float)length * 2 - 1) * .5f;
                    scratch[py * Size + px] = Mathf.Max(scratch[py * Size + px], strength * taper);
                }
            }
            var pixels = new Color32[Size * Size];
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++) {
                    int i = y * Size + x;
                    float slopeX = height[y * Size + (x + 1) % Size] - height[y * Size + (x + Size - 1) % Size];
                    float slopeY = height[(y + 1) % Size * Size + x] - height[(y + Size - 1) % Size * Size + x];
                    pixels[i] = new Color32(Byte(.5f + slopeX * 2), Byte(.5f + slopeY * 2), Byte((grime[i] - .5f) * 1.5f + .5f), Byte(scratch[i]));
                }
            var result = new Texture2D(Size, Size, TextureFormat.RGBA32, true, true) {
                name = "Ship surface detail", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear,
                anisoLevel = 4, hideFlags = HideFlags.HideAndDontSave };
            result.SetPixels32(pixels);
            result.Apply(true, true);
            return result;
        }

        static byte Byte(float value) => (byte)(Mathf.Clamp01(value) * 255 + .5f);
    }
}
