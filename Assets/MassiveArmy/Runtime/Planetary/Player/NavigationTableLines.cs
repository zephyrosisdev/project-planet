using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace MassiveArmy.Planetary
{
    internal sealed class NavigationTableLines : IDisposable
    {
        static readonly int Limits = Shader.PropertyToID("_ChartLimits");
        readonly List<Vector3> vertices = new List<Vector3>(1024);
        readonly List<Vector4> opposite = new List<Vector4>(1024);
        readonly List<Color32> colours = new List<Color32>(1024);
        readonly List<int> triangles = new List<int>(1536);
        readonly Mesh mesh;
        readonly MeshRenderer renderer;
        readonly Material material;
        readonly Bounds bounds;

        internal NavigationTableLines(Transform parent, float halfWidth, float height)
        {
            var lines = new GameObject("Navigation chart lines");
            lines.transform.SetParent(parent, false);
            mesh = new Mesh { name = "Navigation chart lines" };
            mesh.MarkDynamic();
            material = new Material(Resources.Load<Shader>("MassiveArmy/NavigationTableLines"));
            material.SetVector(Limits, new Vector4(halfWidth, height, 0, 0));
            lines.AddComponent<MeshFilter>().sharedMesh = mesh;
            renderer = lines.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.enabled = false;
            bounds = new Bounds(Vector3.up * (height * .5f), new Vector3(halfWidth * 2 + .1f, height + .1f, halfWidth * 2 + .1f));
        }

        internal void Begin()
        {
            vertices.Clear();
            opposite.Clear();
            colours.Clear();
            triangles.Clear();
        }

        internal void Add(Vector3 a, Vector3 b, Color32 colour, float width)
        {
            if ((b - a).sqrMagnitude < .00000001f) return;
            int first = vertices.Count;
            float halfWidth = width * .5f;
            vertices.Add(a); vertices.Add(a); vertices.Add(b); vertices.Add(b);
            opposite.Add(new Vector4(b.x, b.y, b.z, -halfWidth));
            opposite.Add(new Vector4(b.x, b.y, b.z, halfWidth));
            opposite.Add(new Vector4(a.x, a.y, a.z, halfWidth));
            opposite.Add(new Vector4(a.x, a.y, a.z, -halfWidth));
            for (int i = 0; i < 4; i++) colours.Add(colour);
            triangles.Add(first); triangles.Add(first + 1); triangles.Add(first + 2);
            triangles.Add(first + 2); triangles.Add(first + 1); triangles.Add(first + 3);
        }

        internal void Finish(float reveal)
        {
            renderer.enabled = vertices.Count > 0 && reveal > 0;
            if (!renderer.enabled) return;
            var limits = material.GetVector(Limits);
            limits.z = reveal;
            material.SetVector(Limits, limits);
            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, opposite);
            mesh.SetColors(colours);
            mesh.SetTriangles(triangles, 0, false);
            mesh.bounds = bounds;
        }

        public void Dispose()
        {
            ArmyLifetime.Destroy(renderer.gameObject);
            ArmyLifetime.Destroy(mesh);
            ArmyLifetime.Destroy(material);
        }
    }
}
