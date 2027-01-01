using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace MassiveArmy.Planetary
{
    internal sealed class GalaxyBackdrop : IDisposable
    {
        const int DensityWidth = 80, DensityHeight = 32, ViewWidth = 384, ViewHeight = 216;
        readonly GalaxyModel galaxy;
        readonly Material material;
        readonly ComputeShader baker;
        readonly RenderTexture density, cloudView;
        readonly int bakeKernel, viewKernel;
        Vector3 lastObserver, lastRight, lastUp, lastForward;
        Vector4 lastWarp;

        internal int BakeCount { get; private set; }
        internal int ViewCount { get; private set; }
        internal int StarCount => Mathf.Clamp(galaxy.Settings.backgroundStars, 0, 100000);
        internal bool Ready => ViewCount > 0;
        internal long TextureBytes => density == null ? 0 : (DensityWidth * DensityHeight * DensityWidth + ViewWidth * ViewHeight) * 8L;

        internal GalaxyBackdrop(GalaxyModel galaxy)
        {
            this.galaxy = galaxy;
            if (!Application.isEditor)
            {
                var args = Environment.GetCommandLineArgs();
                int index = Array.IndexOf(args, "-galaxy-background-stars");
                if (index >= 0 && index + 1 < args.Length && int.TryParse(args[index + 1], out int stars))
                    galaxy.Settings.backgroundStars = Mathf.Clamp(stars, 0, 100000);
                if (Array.IndexOf(args, "-galaxy-no-nebula") >= 0) galaxy.Settings.nebulae = false;
            }
            material = new Material(Resources.Load<Shader>("MassiveArmy/GalaxyBackdrop"));
            if (!galaxy.Settings.nebulae) return;
            baker = UnityEngine.Object.Instantiate(Resources.Load<ComputeShader>("MassiveArmy/GalaxyNebula"));
            bakeKernel = baker.FindKernel("BakeDensity");
            viewKernel = baker.FindKernel("TraceView");
            density = MakeTexture(DensityWidth, DensityHeight, DensityWidth, "Galaxy nebula density");
            cloudView = MakeTexture(ViewWidth, ViewHeight, 1, "Galaxy nebula view");
            material.SetTexture("_CloudView", cloudView);
        }

        internal static RenderTexture MakeTexture(int width, int height, int depth, string name)
        {
            var texture = new RenderTexture(width, height, 0, RenderTextureFormat.ARGBHalf)
            {
                name = name,
                dimension = depth > 1 ? TextureDimension.Tex3D : TextureDimension.Tex2D,
                volumeDepth = depth,
                enableRandomWrite = true,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            texture.Create();
            return texture;
        }

        internal void Update(Camera view, UniversePosition observer, Vector4 celestialWarp = default,float visibility=1)
        {
            var vp = GL.GetGPUProjectionMatrix(view.projectionMatrix, true) * view.worldToCameraMatrix;
            var right = view.transform.right;
            var up = view.transform.up;
            var forward = view.transform.forward;
            float aspect = view.pixelWidth / (float)Math.Max(1, view.pixelHeight);
            float tan = Mathf.Tan(view.fieldOfView * Mathf.Deg2Rad * .5f);
            float projectionSign = Vector3.Dot((Vector3)vp.GetRow(1), up) < 0 ? -1 : 1;
            if (baker != null && galaxy.Settings.nebulae && galaxy.Settings.nebulaBrightness > 0)
                TraceNebula(observer, right * (aspect * tan), up * (projectionSign * tan), forward, celestialWarp);

            material.SetMatrix("_SkyVP", vp);
            material.SetVector("_SkyCamera", view.transform.position);
            material.SetVector("_SkyRight", right);
            material.SetVector("_SkyUp", up);
            material.SetVector("_CelestialWarp", celestialWarp);
            material.SetVector("_SkyScreen", new Vector4(aspect, tan, view.pixelWidth, view.pixelHeight));
            material.SetInt("_SkySeed", galaxy.Settings.seed);
            material.SetFloat("_StarBrightness", galaxy.Settings.backgroundStarBrightness*visibility);
            material.SetFloat("_NebulaBrightness", galaxy.Settings.nebulaBrightness*visibility);
        }

        void TraceNebula(UniversePosition observer, Vector3 right, Vector3 up, Vector3 forward, Vector4 warp)
        {
            var position = (observer.RelativeTo(galaxy.Origin) * (1 / Math.Max(1, galaxy.Settings.galaxyRadius))).Float;
            if (Ready && position.Equals(lastObserver) && right.Equals(lastRight) && up.Equals(lastUp) &&
                forward.Equals(lastForward) && warp.Equals(lastWarp)) return;
            if (BakeCount == 0)
            {
                // The medium stays in galaxy coordinates for the life of the view.
                baker.SetInt("_Seed", galaxy.Settings.seed);
                baker.SetTexture(bakeKernel, "_DensityOutput", density);
                baker.Dispatch(bakeKernel, DensityWidth / 4, DensityHeight / 4, DensityWidth / 4);
                BakeCount++;
            }
            baker.SetVector("_Observer", position);
            baker.SetVector("_RayRight", right);
            baker.SetVector("_RayUp", up);
            baker.SetVector("_RayForward", forward);
            baker.SetVector("_CelestialWarp", warp);
            baker.SetTexture(viewKernel, "_NebulaDensity", density);
            baker.SetTexture(viewKernel, "_CloudView", cloudView);
            baker.Dispatch(viewKernel, ViewWidth / 8, ViewHeight / 8, 1);
            lastObserver = position;
            lastRight = right;
            lastUp = up;
            lastForward = forward;
            lastWarp = warp;
            ViewCount++;
        }

        /// <summary>Draws the backdrop into one face of a sky cube, with no warp and full visibility.</summary>
        internal void DrawFace(CommandBuffer cmd, MaterialPropertyBlock face, RenderTexture clouds, UniversePosition observer, Matrix4x4 vp, Vector3 right, Vector3 up, Vector3 forward, int size, float starScale)
        {
            face.SetMatrix("_SkyVP", vp);
            face.SetVector("_SkyCamera", Vector4.zero);
            face.SetVector("_SkyRight", right);
            face.SetVector("_SkyUp", up);
            face.SetVector("_SkyScreen", new Vector4(1, 1, size, size));
            face.SetFloat("_StarBrightness", galaxy.Settings.backgroundStarBrightness * starScale);
            face.SetFloat("_NebulaBrightness", galaxy.Settings.nebulaBrightness);
            if (Ready && galaxy.Settings.nebulae && galaxy.Settings.nebulaBrightness > 0)
            {
                var position = (observer.RelativeTo(galaxy.Origin) * (1 / Math.Max(1, galaxy.Settings.galaxyRadius))).Float;
                cmd.SetComputeVectorParam(baker, "_Observer", position);
                cmd.SetComputeVectorParam(baker, "_RayRight", right);
                cmd.SetComputeVectorParam(baker, "_RayUp", up);
                cmd.SetComputeVectorParam(baker, "_RayForward", forward);
                cmd.SetComputeVectorParam(baker, "_CelestialWarp", Vector4.zero);
                cmd.SetComputeTextureParam(baker, viewKernel, "_NebulaDensity", density);
                cmd.SetComputeTextureParam(baker, viewKernel, "_CloudView", clouds);
                cmd.DispatchCompute(baker, viewKernel, clouds.width / 8, clouds.height / 8, 1);
                face.SetTexture("_CloudView", clouds);
                cmd.DrawProcedural(Matrix4x4.identity, material, 0, MeshTopology.Triangles, 3, 1, face);
            }
            if (StarCount > 0 && galaxy.Settings.backgroundStarBrightness > 0)
                cmd.DrawProcedural(Matrix4x4.identity, material, 1, MeshTopology.Triangles, 6, StarCount, face);
        }

        internal void Draw(CommandBuffer cmd)
        {
            if (Ready && galaxy.Settings.nebulae && galaxy.Settings.nebulaBrightness > 0)
                cmd.DrawProcedural(Matrix4x4.identity, material, 0, MeshTopology.Triangles, 3);
            if (StarCount > 0 && galaxy.Settings.backgroundStarBrightness > 0)
                cmd.DrawProcedural(Matrix4x4.identity, material, 1, MeshTopology.Triangles, 6, StarCount);
        }

        public void Dispose()
        {
            if (density != null) density.Release();
            if (cloudView != null) cloudView.Release();
            ArmyLifetime.Destroy(density);
            ArmyLifetime.Destroy(cloudView);
            ArmyLifetime.Destroy(baker);
            ArmyLifetime.Destroy(material);
        }
    }
}
