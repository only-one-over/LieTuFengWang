using System;
using System.Linq;
using UnityEngine;

namespace RiverMarch.Editor
{
    // Transfer rest pose and weights offline. Neither the source rig nor its Animator ships.
    internal static class BattleSkinFit
    {
        internal static string Target(string name, bool infantry)
        {
            string side = name.EndsWith("_L") ? "Left" : "Right";
            string suffix = side == "Left" ? "_L" : "_R";
            return name.Split('_')[0] switch
            {
                "Root" => "root",
                "Hips" => infantry ? "pelvis" : "Hips",
                "Spine" when name=="Spine_01" => infantry ? "spine" : "Spine",
                "Spine" => infantry ? "chest" : "Chest",
                "Neck" => infantry ? "neck" : "Neck",
                "Head" or "Eyes" or "Eyebrows" => infantry ? "head" : "Head",
                "Clavicle" => infantry ? "clavicle"+suffix : side+"Shoulder",
                "Shoulder" => infantry ? "upper_arm"+suffix : side+"UpperArm",
                "Elbow" => infantry ? "lower_arm"+suffix : side+"LowerArm",
                "Hand" => infantry ? "hand"+suffix : side+"Hand",
                "UpperLeg" => infantry ? "thigh"+suffix : side+"UpperLeg",
                "LowerLeg" => infantry ? "shin"+suffix : side+"LowerLeg",
                "Ankle" or "Ball" or "Toes" => infantry ? "foot"+suffix : side+"Foot",
                _ => null
            };
        }

        static Matrix4x4 ToRoot(SkinnedMeshRenderer r) =>
            r.transform.root.worldToLocalMatrix * r.localToWorldMatrix;

        static Vector3[] RestPositions(SkinnedMeshRenderer r) =>
            r.sharedMesh.bindposes.Select(b => (ToRoot(r)*b.inverse).MultiplyPoint3x4(Vector3.zero)).ToArray();

        internal static Mesh Fit(SkinnedMeshRenderer source, SkinnedMeshRenderer body, bool infantry)
        {
            var src = source.bones;
            var dst = body.bones;
            var from = RestPositions(source);
            var to = RestPositions(body);
            var indices = new int[src.Length];
            var maps = new Matrix4x4[src.Length];
            var local = ToRoot(body).inverse;
            var world = ToRoot(source);
            for (int i=0; i<src.Length; ++i)
            {
                Transform bone = src[i];
                while (bone && Target(bone.name, infantry)==null) bone = bone.parent;
                if (!bone) throw new InvalidOperationException("Unknown bone "+src[i].name);
                if (bone.name=="Eyes" || bone.name=="Eyebrows") bone = src.First(b=>b.name=="Head");
                if (bone.name.StartsWith("Ball_") || bone.name.StartsWith("Toes_"))
                    bone = src.First(b=>b.name=="Ankle_"+bone.name[^1]);
                string target = Target(bone.name, infantry);
                int j = indices[i] = Array.FindIndex(dst, b=>b.name==target);
                if (j<0) throw new InvalidOperationException(body.name+" missing "+target);
                int anchor = Array.IndexOf(src,bone);
                Quaternion rotation = Quaternion.identity;
                float scale = 1;
                if (bone.name.StartsWith("Shoulder_") || bone.name.StartsWith("Elbow_") || bone.name.StartsWith("Hand_"))
                {
                    bool upper = bone.name.StartsWith("Shoulder_");
                    string side = bone.name.Substring(bone.name.Length-2);
                    var start = (upper ? "Shoulder" : "Elbow")+side;
                    var end = (upper ? "Elbow" : "Hand")+side;
                    Vector3 u = from[Array.FindIndex(src,b=>b.name==end)]-from[Array.FindIndex(src,b=>b.name==start)];
                    Vector3 v = to[Array.FindIndex(dst,b=>b.name==Target(end,infantry))]-to[Array.FindIndex(dst,b=>b.name==Target(start,infantry))];
                    rotation = Quaternion.FromToRotation(u,v);
                    scale = Mathf.Clamp(v.magnitude/u.magnitude,.86f,1.06f);
                }
                maps[i] = local * Matrix4x4.TRS(to[j],rotation,Vector3.one*scale)
                    * Matrix4x4.Translate(-from[anchor]) * world;
            }

            var mesh = UnityEngine.Object.Instantiate(source.sharedMesh);
            var vertices = mesh.vertices;
            var normals = mesh.normals;
            var weights = mesh.boneWeights;
            for (int i=0; i<vertices.Length; ++i)
            {
                var w = weights[i];
                Vector3 p = Vector3.zero, n = Vector3.zero;
                void Add(int index, float weight)
                {
                    if (weight<=0) return;
                    p += maps[index].MultiplyPoint3x4(vertices[i])*weight;
                    n += maps[index].MultiplyVector(normals[i])*weight;
                }
                Add(w.boneIndex0,w.weight0);
                Add(w.boneIndex1,w.weight1);
                Add(w.boneIndex2,w.weight2);
                Add(w.boneIndex3,w.weight3);
                w.boneIndex0 = indices[w.boneIndex0];
                w.boneIndex1 = indices[w.boneIndex1];
                w.boneIndex2 = indices[w.boneIndex2];
                w.boneIndex3 = indices[w.boneIndex3];
                vertices[i] = p;
                normals[i] = n.normalized;
                weights[i] = w;
            }
            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.tangents = null;
            mesh.bindposes = body.sharedMesh.bindposes;
            mesh.boneWeights = weights;
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
