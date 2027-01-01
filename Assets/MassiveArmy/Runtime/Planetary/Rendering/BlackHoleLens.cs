using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace MassiveArmy.Planetary
{
    /// <summary>A wormhole a fold core is holding open: where it is, how wide, and where it leads.</summary>
    internal struct FoldMouth { public UniversePosition position, far; public float radius; /// <summary>Already crossed, and closing.</summary>
        public bool behind; /// <summary>Kept open, so the ship may go back; behind then tells which end this is.</summary>
        public bool held; }

    /// <summary>Bends the sky round the largest black hole and the largest wormhole in view, both at once. Light met by the
    /// nearer one goes on past the other. A wormhole also shows the sky at its far end, from a second cube map, with the
    /// largest black hole there. It owns a cube map of the unbent sky, kept only while either is big enough to see.</summary>
    internal sealed class BlackHoleLens : IDisposable
    {
        const int Size = 1536, CloudSize = 256;
        /// <summary>Smallest shadow, in pixels across half of it, worth a lens. Below this the ring icon stands in.</summary>
        const float SmallestShadow = .75f;
        // Sampling right, texture down and outward axes of each cube face.
        static readonly Vector3[] rights = { Vector3.back, Vector3.forward, Vector3.right, Vector3.right, Vector3.right, Vector3.left };
        static readonly Vector3[] downs = { Vector3.down, Vector3.down, Vector3.forward, Vector3.back, Vector3.down, Vector3.down };
        static readonly Vector3[] outs = { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };

        readonly GalaxyModel galaxy;
        readonly Material material;
        readonly CommandBuffer capture = new CommandBuffer { name = "Black hole sky capture" };
        readonly MaterialPropertyBlock face = new MaterialPropertyBlock();
        RenderTexture sky, farSky;
        readonly RenderTexture[] clouds = new RenderTexture[6];
        int nextFace, idleFrames, mouthIdle, farFace, farHole = -1;
        FoldMouth fold;
        bool folding, wasFolding, wasBehind, wasHeld;
        int farNode = -1;
        ComputeBuffer farStars;
        GalaxySkyRenderer.Star[] farRecords;
        /// <summary>Stands for a fold core's mouth where a node is expected.</summary>
        const int FoldNode = -2;

        /// <summary>Galaxy nodes being drawn, or -1. The mouth may also be FoldNode.</summary>
        internal int Hole { get; private set; } = -1;
        internal int Mouth { get; private set; } = -1;
        /// <summary>Drawn here, so its icon must not be.</summary>
        internal bool Shows(int node) => node == Hole || node == Mouth;
        bool mouthFirst;
        internal long TextureBytes => sky == null ? 0 : (farSky == null ? 6L : 12L) * Size * Size * 4 + 6L * CloudSize * CloudSize * 8;

        internal BlackHoleLens(GalaxyModel galaxy)
        {
            this.galaxy = galaxy;
            material = new Material(Resources.Load<Shader>("MassiveArmy/BlackHoleLens"));
        }

        /// <summary>Picks the hole and the mouth before the star catalogue is written, so its icon can be hidden.</summary>
        internal void Choose(Camera view, UniversePosition observer, FoldMouth opening = default)
        {
            fold = opening; folding = opening.radius > 0;
            float pixel = 2 * Mathf.Tan(view.fieldOfView * Mathf.Deg2Rad * .5f) / Math.Max(1, view.pixelHeight);
            smallest = SmallestShadow * pixel;
            Hole = LargestHole(observer, Hole);
            double best = smallest;
            int shown = Mouth; Mouth = -1;
            foreach (int node in galaxy.MouthNodes)
            {
                double size = galaxy.Nodes[node].radius / Math.Max(1, galaxy.Origin.Add(galaxy.Current[node].position).RelativeTo(observer).Magnitude);
                if (node == shown) size *= 1.3;
                if (size > best) { best = size; Mouth = node; }
            }
            if (folding) Mouth = FoldNode;
            if (Mouth != -1) mouthIdle = 0;
            else
            {
                // The next one leads somewhere else, so nothing of this far sky may be reused.
                farNode = farHole = -1; wasBehind = wasHeld = false;
                if (farSky != null && ++mouthIdle > 600) ReleaseFar();
            }
            if (Hole != -1 || Mouth != -1) idleFrames = 0;
            else if (sky != null && ++idleFrames > 600) Release();
        }
        double smallest;
        int LargestHole(UniversePosition from, int shown)
        {
            double best = smallest; int found = -1;
            for (int i = 0; i < galaxy.HoleNodes.Length + galaxy.WhiteNodes.Length; i++)
            {
                int node = i < galaxy.HoleNodes.Length ? galaxy.HoleNodes[i] : galaxy.WhiteNodes[i - galaxy.HoleNodes.Length];
                double shadow = 2.598 * galaxy.Nodes[node].radius / Math.Max(1, galaxy.Origin.Add(galaxy.Current[node].position).RelativeTo(from).Magnitude);
                // Two of a size would otherwise take turns.
                if (node == shown) shadow *= 1.3;
                if (shadow > best) { best = shadow; found = node; }
            }
            return found;
        }

        /// <summary>From whoever is watching to a mouth. Aboard, that is measured from the middle of the ship, because the ship
        /// crosses all at once when its middle does. Measured from the pilot, up at the bow, the view would reach the throat
        /// early, stand still, and then jump by the length of the nose.</summary>
        internal static Double3 ToMouth(UniversePosition mouth, UniversePosition observer, UniversePosition? ship) => mouth.RelativeTo(ship ?? observer);

        internal void Update(Camera view, UniversePosition observer, Vector4 warp, float visibility, GalaxyBackdrop backdrop, Material stars, int starCount, UniversePosition? ship = null)
        {
            if (Hole == -1 && Mouth == -1) return;
            var transform = view.transform;
            float tan = Mathf.Tan(view.fieldOfView * Mathf.Deg2Rad * .5f), aspect = view.pixelWidth / (float)Math.Max(1, view.pixelHeight);
            material.SetMatrix("_LensVP", GL.GetGPUProjectionMatrix(view.projectionMatrix, true) * view.worldToCameraMatrix);
            material.SetVector("_LensCamera", transform.position);
            material.SetVector("_LensForward", transform.forward);
            material.SetVector("_LensRight", transform.right * (tan * aspect));
            material.SetVector("_LensUp", transform.up * tan);
            double holeAway = double.MaxValue, mouthAway = double.MaxValue;
            if (Hole >= 0) { var offset = galaxy.Origin.Add(galaxy.Current[Hole].position).RelativeTo(observer); holeAway = offset.Magnitude; PlaceHole(offset, warp); }
            if (Mouth != -1)
            {
                var mouthOffset = ToMouth(Mouth >= 0 ? galaxy.Origin.Add(galaxy.Current[Mouth].position) : fold.position, observer, ship);
                mouthAway = mouthOffset.Magnitude; PlaceMouth(mouthOffset, warp);
            }
            mouthFirst = mouthAway <= holeAway;
            material.SetVector("_LensShared", new Vector4(visibility, Time.time % 4000));
            material.SetVector("_CelestialWarp", warp);

            CheckCrossing();
            bool fresh = sky == null;
            if (fresh) Allocate();
            capture.Clear();
            float scale = tan / Math.Max(1, view.pixelHeight) * Size;
            for (int i = 0; i < (fresh ? 6 : 1); i++)
            {
                Capture(nextFace, observer, backdrop, stars, starCount, scale * scale);
                nextFace = (nextFace + 1) % 6;
            }
            if (Mouth != -1) UpdateFar(backdrop, stars, starCount, scale * scale);
            // 1: the hole is seen past the mouth. 2: the mouth is seen past the hole.
            material.SetVector("_LensOrder", new Vector4(Hole < 0 || Mouth == -1 || farSky == null ? 0 : mouthFirst ? 1 : 2, farHole >= 0 && mouthFirst ? 1 : 0, Hole >= 0 && galaxy.Nodes[Hole].White ? 1 : 0, farHole >= 0 && galaxy.Nodes[farHole].White ? 1 : 0));
            Graphics.ExecuteCommandBuffer(capture);
        }

        Vector3 GasNormal(int node) => galaxy.Nodes[node].SpinAxis;
        void PlaceHole(Double3 offset, Vector4 warp)
        {
            double radius = galaxy.Nodes[Hole].radius;
            var seen = offset.Float;
            seen -= CelestialWarpProjection.DepthShift(seen, (float)radius, warp);
            float distance = Mathf.Max(1.03f, seen.magnitude / (float)radius), cap = 6 * Mathf.Sqrt(2 / distance);
            var direction = offset.Float.normalized; var normal = GasNormal(Hole);
            material.SetVector("_LensHole", new Vector4(direction.x, direction.y, direction.z, distance));
            material.SetVector("_LensNormal", new Vector4(normal.x, normal.y, normal.z, (float)radius));
            material.SetVector("_LensView", new Vector4(cap, QuadWidth(cap, warp)));
        }
        void PlaceMouth(Double3 offset, Vector4 warp)
        {
            double radius = Mouth >= 0 ? galaxy.Nodes[Mouth].radius : fold.radius;
            var seen = offset.Float;
            seen -= CelestialWarpProjection.DepthShift(seen, (float)radius, warp);
            float distance = Mathf.Max(1.00001f, (float)Wormhole.Width(seen.magnitude / radius)), cap = 9 / distance;
            var direction = offset.Float.normalized;
            material.SetVector("_MouthHole", new Vector4(direction.x, direction.y, direction.z, distance));
            material.SetVector("_MouthView", new Vector4(cap, QuadWidth(cap, warp), (float)radius));
        }
        // Zero draws over the whole screen.
        static float QuadWidth(float cap, Vector4 warp) => cap > .6f || warp.w > 0 ? 0 : Mathf.Tan(cap);

        // Going through swaps the two skies: what was the far one is now overhead.
        void CheckCrossing()
        {
            bool folded = folding && (fold.held ? wasHeld && fold.behind != wasBehind : fold.behind && !wasBehind) && Mouth == FoldNode && farNode == FoldNode; wasBehind = folding && fold.behind; wasHeld = folding && fold.held;
            if (folded && sky != null && farSky != null)
            {
                (sky, farSky) = (farSky, sky);
                material.SetTexture("_LensSky", sky); material.SetTexture("_LensFar", farSky);
            }
            else if (sky != null && farSky != null && farNode >= 0 && Mouth >= 0 && galaxy.Nodes[Mouth].partner == farNode && Mouth != farNode)
            {
                (sky, farSky) = (farSky, sky);
                material.SetTexture("_LensSky", sky); material.SetTexture("_LensFar", farSky);
                farNode = Mouth;
            }
        }

        void UpdateFar(GalaxyBackdrop backdrop, Material stars, int starCount, float starScale)
        {
            bool fresh = farSky == null || farNode != Mouth || folding != wasFolding;
            if (farSky == null) { farSky = Cube("Wormhole far sky"); material.SetTexture("_LensFar", farSky); }
            farNode = Mouth; wasFolding = folding;
            var eye = Mouth >= 0 ? galaxy.Origin.Add(galaxy.Current[galaxy.Nodes[Mouth].partner].position) : fold.far;
            farHole = LargestHole(eye, farHole);
            if (farHole >= 0)
            {
                var away = galaxy.Origin.Add(galaxy.Current[farHole].position).RelativeTo(eye); var direction = away.Float.normalized; var normal = GasNormal(farHole);
                material.SetVector("_FarHole", new Vector4(direction.x, direction.y, direction.z, Mathf.Max(1.03f, (float)(away.Magnitude / galaxy.Nodes[farHole].radius))));
                material.SetVector("_FarNormal", normal);
            }
            if (farStars == null || farStars.count != starCount)
            {
                farStars?.Release();
                farStars = new ComputeBuffer(starCount, 48); farRecords = new GalaxySkyRenderer.Star[starCount];
            }
            int n = 0;
            foreach (var body in galaxy.Nodes)
            {
                if (n == starCount || !GalaxySkyRenderer.Drawn(body)) continue;
                var d = galaxy.Origin.Add(galaxy.Current[body.id].position).RelativeTo(eye).Float;
                // The mouth itself is where the eye is, so it never appears in its own view.
                bool self = d.magnitude <= body.radius * 1.5f;
                farRecords[n++] = GalaxySkyRenderer.Record(body, d, self || mouthFirst && body.id == farHole ? 1 : 0, 1);
            }
            farStars.SetData(farRecords);
            for (int i = 0; i < (fresh ? 6 : 1); i++)
            {
                Capture(farFace, eye, backdrop, stars, starCount, starScale, true);
                farFace = (farFace + 1) % 6;
            }
        }

        void Capture(int index, UniversePosition observer, GalaxyBackdrop backdrop, Material stars, int starCount, float starScale, bool far = false)
        {
            Vector3 right = rights[index], up = -downs[index], forward = outs[index];
            var vp = Matrix4x4.zero;
            vp.SetRow(0, right);
            vp.SetRow(1, up);
            vp.SetRow(2, forward * .5f);
            vp.SetRow(3, forward);
            face.Clear();
            face.SetVector("_CelestialWarp", Vector4.zero);
            face.SetMatrix("_GalaxyVP", vp);
            face.SetVector("_GalaxyCamera", Vector4.zero);
            face.SetVector("_GalaxyRight", right);
            face.SetVector("_GalaxyUp", up);
            face.SetVector("_GalaxyScreen", new Vector4(Size, Size, 1, 0));
            face.SetVector("_GalaxyForeground", Vector4.zero);
            face.SetFloat("_GalaxyBackgroundVisibility", 1);
            if (far) face.SetBuffer("_GalaxyStars", farStars);
            capture.SetRenderTarget(far ? farSky : sky, 0, (CubemapFace)index);
            capture.ClearRenderTarget(false, true, Color.black);
            backdrop.DrawFace(capture, face, clouds[index], observer, vp, right, up, forward, Size, starScale);
            capture.DrawProcedural(Matrix4x4.identity, stars, 0, MeshTopology.Triangles, 6, starCount, face);
        }

        /// <summary>The inside of a black hole, and the glare that clears as the white hole throws the ship out. The way it is
        /// going, and seconds since it went in.</summary>
        internal void Pass(Vector4 passage, Camera view)
        {
            passing = passage.w > 0 && passage.w < PlanetSpacecraft.PassageInside + 4;
            if (!passing) return;
            float tan = Mathf.Tan(view.fieldOfView * Mathf.Deg2Rad * .5f), aspect = view.pixelWidth / (float)Math.Max(1, view.pixelHeight); var transform = view.transform;
            material.SetMatrix("_LensVP", GL.GetGPUProjectionMatrix(view.projectionMatrix, true) * view.worldToCameraMatrix);
            material.SetVector("_LensCamera", transform.position); material.SetVector("_LensForward", transform.forward);
            material.SetVector("_LensRight", transform.right * (tan * aspect)); material.SetVector("_LensUp", transform.up * tan);
            material.SetVector("_Passage", passage); material.SetFloat("_PassageInside", PlanetSpacecraft.PassageInside);
        }
        bool passing;

        internal void Draw(CommandBuffer cmd)
        {
            DrawLenses(cmd);
            if (passing) Pass(cmd, 4);
        }
        void DrawLenses(CommandBuffer cmd)
        {
            if (sky == null) return;
            bool mouth = Mouth != -1 && farSky != null;
            // The farther one first. Depth only after both, or the one's would cut the other out.
            if (mouth && !mouthFirst) Pass(cmd, 2);
            if (Hole >= 0) Pass(cmd, 0);
            if (mouth && mouthFirst) Pass(cmd, 2);
            // The dark disc would cut a hole in the view from inside it.
            if (passing) return;
            if (Hole >= 0) Pass(cmd, 1);
            if (mouth) Pass(cmd, 3);
        }
        void Pass(CommandBuffer cmd, int pass) => cmd.DrawProcedural(Matrix4x4.identity, material, pass, MeshTopology.Triangles, 6);

        static RenderTexture Cube(string name)
        {
            var cube = new RenderTexture(Size, Size, 0, RenderTextureFormat.RGB111110Float) { name = name, dimension = TextureDimension.Cube, filterMode = FilterMode.Bilinear };
            cube.Create();
            return cube;
        }

        void Allocate()
        {
            sky = Cube("Black hole sky");
            for (int i = 0; i < 6; i++) clouds[i] = GalaxyBackdrop.MakeTexture(CloudSize, CloudSize, 1, "Black hole nebula face");
            material.SetTexture("_LensSky", sky);
            nextFace = 0;
        }

        void Release()
        {
            if (sky == null) return;
            sky.Release();
            ArmyLifetime.Destroy(sky);
            sky = null;
            ReleaseFar();
            for (int i = 0; i < 6; i++) { clouds[i].Release(); ArmyLifetime.Destroy(clouds[i]); clouds[i] = null; }
        }

        void ReleaseFar()
        {
            if (farSky != null) { farSky.Release(); ArmyLifetime.Destroy(farSky); farSky = null; }
            farStars?.Release(); farStars = null; farNode = farHole = -1;
        }

        public void Dispose()
        {
            Release();
            capture.Dispose();
            ArmyLifetime.Destroy(material);
        }
    }
}
