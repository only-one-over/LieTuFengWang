using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RiverMarch.Editor
{
    internal static class BattleMeshLevels
    {
        // Keep only referenced vertices. The generated ranges share their source vertex buffer.
        internal static Mesh Reduce(Mesh source, int level)
        {
            var temp = Object.Instantiate(source);
            try
            {
                MeshLodUtility.GenerateMeshLods(temp, level + 1);
                var indices = temp.GetIndices(0, Mathf.Min(level, temp.GetLods(0).Length - 1), true);
                var used = indices.Distinct().ToArray();
                var remap = new int[temp.vertexCount];
                for (int i=0; i<used.Length; ++i) remap[used[i]]=i;
                T[] Pick<T>(T[] values) => used.Select(i=>values[i]).ToArray();
                var mesh = new Mesh {
                    vertices = Pick(temp.vertices), normals = Pick(temp.normals),
                    uv = Pick(temp.uv), bindposes = temp.bindposes, boneWeights = Pick(temp.boneWeights),
                    triangles = indices.Select(i=>remap[i]).ToArray()
                };
                mesh.RecalculateBounds();
                Debug.Log($"[BattleLOD] {source.name} level {level}: {indices.Length/3} tris, {used.Length} verts");
                return mesh;
            }
            finally { Object.DestroyImmediate(temp); }
        }

        // Reuse the original animation texture: its bone indices follow depth-first order under root.
        internal static Mesh BakeCrowd(GameObject prefab, params string[] gear)
        {
            var renderers = prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            var body = renderers.Single(r=>r.name.EndsWith("LOD2"));
            var root = body.bones.Single(b=>b.name=="root");
            var bones = root.GetComponentsInChildren<Transform>(true);
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var tangents = new List<Vector4>();
            var uv = new List<Vector2>();
            var indices = new List<Vector4>();
            var weights = new List<Vector4>();
            var triangles = new List<int>();
            void Add(SkinnedMeshRenderer renderer, Mesh mesh, bool isBody)
            {
                var toRoot = prefab.transform.worldToLocalMatrix * renderer.localToWorldMatrix;
                var lookup = renderer.bones.Select(b=>Array.IndexOf(bones,b)).ToArray();
                if (lookup.Any(i=>i<0)) throw new InvalidOperationException("Missing animation bone");
                int offset = vertices.Count;
                triangles.AddRange(mesh.triangles.Select(i=>i+offset));
                var positions = mesh.vertices;
                var ns = mesh.normals;
                var coords = mesh.uv;
                var skin = mesh.boneWeights;
                for (int i=0; i<positions.Length; ++i)
                {
                    vertices.Add(toRoot.MultiplyPoint3x4(positions[i]));
                    Vector3 n = toRoot.MultiplyVector(ns[i]).normalized;
                    normals.Add(n);
                    Vector3 tangent = Vector3.Cross(Mathf.Abs(n.y)>.95f ? Vector3.right : Vector3.up,n).normalized;
                    tangents.Add(new Vector4(tangent.x,tangent.y,tangent.z,1));
                    // UVs in [3,4] select the two outfit palettes. Weapons keep their original atlas.
                    float atlas = isBody ? 3 : renderer.sharedMesh.name.StartsWith("Kit")
                        ? (renderer.sharedMesh.name.EndsWith("Halberd") ? 9 : 6) : 0;
                    uv.Add(coords[i]+new Vector2(atlas,0));
                    BoneWeight w = skin[i];
                    indices.Add(new Vector4(lookup[w.boneIndex0],lookup[w.boneIndex1],lookup[w.boneIndex2],lookup[w.boneIndex3]));
                    weights.Add(new Vector4(w.weight0,w.weight1,w.weight2,w.weight3));
                }
            }
            Add(body,body.sharedMesh,true);
            foreach (var part in gear)
            {
                var renderer = renderers.Single(r=>r.name==part);
                var reduced = Reduce(renderer.sharedMesh,1);
                Add(renderer,reduced,false);
                Object.DestroyImmediate(reduced);
            }
            var result = new Mesh();
            result.SetVertices(vertices);
            result.SetNormals(normals);
            result.SetTangents(tangents);
            result.SetUVs(0,uv);
            result.SetUVs(1,indices);
            result.SetUVs(2,weights);
            result.SetTriangles(triangles,0);
            result.bounds = new Bounds(new Vector3(0,1,0),new Vector3(3,3,4));
            return result;
        }
    }
}
