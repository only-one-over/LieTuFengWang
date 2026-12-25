using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace RiverMarch.Editor
{
    public static partial class BattleArtBuilder
    {
        sealed class Joint
        {
            public Transform from, to;
            public Quaternion offset;
            public string path;
            public List<Quaternion> rotations = new();
        }

        static GameObject General(GameObject source, GameObject legacy, string actor, string costume, Material paint)
        {
            var model = Object.Instantiate(source);
            try
            {
                model.name = actor;
                var skin = model.GetComponentsInChildren<SkinnedMeshRenderer>(true).Single(r=>r.name==costume);
                for (var p=skin.transform; p; p=p.parent) p.gameObject.SetActive(true);
                foreach (var other in model.GetComponentsInChildren<Renderer>(true))
                    if (other!=skin)
                    {
                        if (other.transform.childCount==0 && other.gameObject!=model)
                            Object.DestroyImmediate(other.gameObject);
                        else Object.DestroyImmediate(other);
                    }
                foreach (var f in model.GetComponentsInChildren<MeshFilter>(true)) Object.DestroyImmediate(f);
                skin.enabled=true;
                skin.sharedMaterials=new[]{paint};
                var old = legacy.GetComponentsInChildren<Transform>(true).ToDictionary(t=>t.name);
                var native = new HashSet<Transform>(skin.bones);
                var bones = native.Where(t=>BattleSkinFit.Target(t.name,false)!=null)
                    .ToDictionary(t=>t.name);
                var joints = new List<Joint>();
                // Store the difference between bind frames, including the A/T pose angle.
                foreach (var t in model.GetComponentsInChildren<Transform>(true))
                {
                    if (!native.Contains(t)) continue;
                    string key = BattleSkinFit.Target(t.name,false);
                    if (key==null || !old.TryGetValue(key,out var src) ||
                        t.name.StartsWith("Eyes") || t.name.StartsWith("Eyebrows") ||
                        t.name.StartsWith("Ball_") || t.name.StartsWith("Toes_")) continue;
                    var correction=Quaternion.identity;
                    if (t.name.StartsWith("Shoulder_") || t.name.StartsWith("Elbow_") || t.name.StartsWith("Hand_"))
                    {
                        string side=t.name.Substring(t.name.Length-2);
                        bool upper=t.name.StartsWith("Shoulder_");
                        string a=(upper?"Shoulder":"Elbow")+side, b=(upper?"Elbow":"Hand")+side;
                        correction=Quaternion.FromToRotation(bones[b].position-bones[a].position,
                            old[BattleSkinFit.Target(b,false)].position-old[BattleSkinFit.Target(a,false)].position);
                    }
                    joints.Add(new Joint {from=src,to=t,offset=Quaternion.Inverse(src.rotation)*correction*t.rotation,
                        path=AnimationUtility.CalculateTransformPath(t,model.transform)});
                }
                var hip=joints.Single(j=>j.to.name=="Hips");
                Vector3 start=hip.from.position, origin=hip.to.position;
                float ratio=origin.y/Mathf.Max(.01f,start.y);
                foreach (var gear in legacy.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (!gear.name.StartsWith("Weapon_") && !gear.name.StartsWith("Gear_")) continue;
                    string anchor=gear.name switch {
                        "Weapon_Bow"=>"LeftHand", "Gear_Quiver"=>"Chest",
                        "Weapon_LuBlade_Hip"=>"Hips", _=>"RightHand"
                    };
                    var joint=anchor=="Chest" ? joints.Single(j=>j.to.name=="Spine_03")
                        : joints.Single(j=>j.from.name==anchor);
                    var mount=new GameObject(gear.name);
                    mount.transform.SetParent(joint.to,false);
                    var baked=new Mesh();
                    gear.BakeMesh(baked);
                    // Freeze the old skin in grip space so weapons need no legacy bones.
                    var frame=Matrix4x4.TRS(joint.from.position,joint.from.rotation*joint.offset,joint.to.lossyScale);
                    var mesh=new Mesh();
                    mesh.CombineMeshes(Enumerable.Range(0,baked.subMeshCount).Select(i=>new CombineInstance{
                        mesh=baked,subMeshIndex=i,transform=frame.inverse*gear.transform.localToWorldMatrix
                    }).ToArray(),false,true);
                    Object.DestroyImmediate(baked);
                    mount.AddComponent<MeshFilter>().sharedMesh=Save(mesh,Output+actor+"_"+gear.name+".asset");
                    mount.AddComponent<MeshRenderer>().sharedMaterials=gear.sharedMaterials;
                    mount.SetActive(gear.gameObject.activeSelf);
                }
                var hand=joints.Single(j=>j.from.name=="RightHand");
                if (old.TryGetValue("BladeTrailTip",out var tip))
                {
                    var trail=Object.Instantiate(tip.gameObject,hand.to,false);
                    trail.name=tip.name;
                    trail.transform.localPosition=Matrix4x4.TRS(hand.from.position,hand.from.rotation*hand.offset,
                        hand.to.lossyScale).inverse.MultiplyPoint3x4(tip.position);
                }

                var anim=model.GetComponent<Animator>();
                if (!anim) anim=model.AddComponent<Animator>();
                anim.applyRootMotion=false;
                anim.avatar=null;
                var ctrl=legacy.GetComponentInChildren<Animator>(true).runtimeAnimatorController;
                var overrides=new AnimatorOverrideController(ctrl);
                var clips=new List<KeyValuePair<AnimationClip,AnimationClip>>();
                string dir=Output+actor+"Motion/";
                Directory.CreateDirectory(dir);
                AssetDatabase.Refresh();
                foreach (var clip in ctrl.animationClips.Distinct())
                {
                    var result=new AnimationClip {frameRate=30};
                    int frames=Mathf.Max(1,Mathf.CeilToInt(clip.length*30));
                    float dt=clip.length/frames;
                    var positions=new List<Vector3>();
                    foreach (var j in joints) j.rotations.Clear();
                    for (int i=0;i<=frames;i++)
                    {
                        clip.SampleAnimation(legacy,i*dt);
                        foreach (var j in joints)
                        {
                            j.to.rotation=j.from.rotation*j.offset;
                            j.rotations.Add(j.to.localRotation);
                        }
                        hip.to.position=origin+(hip.from.position-start)*ratio;
                        positions.Add(hip.to.localPosition);
                    }
                    var bindings=new List<EditorCurveBinding>();
                    var curves=new List<AnimationCurve>();
                    void Curve(string path,string prop,IEnumerable<float> values)
                    {
                        bindings.Add(EditorCurveBinding.FloatCurve(path,typeof(Transform),prop));
                        curves.Add(new AnimationCurve(values.Select((v,i)=>new Keyframe(i*dt,v)).ToArray()));
                    }
                    foreach (var j in joints)
                        for (int k=0;k<4;k++) Curve(j.path,"m_LocalRotation."+"xyzw"[k],j.rotations.Select(q=>q[k]));
                    for (int k=0;k<3;k++) Curve(hip.path,"m_LocalPosition."+"xyz"[k],positions.Select(v=>v[k]));
                    AnimationUtility.SetEditorCurves(result,bindings.ToArray(),curves.ToArray());
                    result.EnsureQuaternionContinuity();
                    var settings=AnimationUtility.GetAnimationClipSettings(result);
                    settings.loopTime=clip.isLooping;
                    AnimationUtility.SetAnimationClipSettings(result,settings);
                    AnimationUtility.SetAnimationEvents(result,AnimationUtility.GetAnimationEvents(clip));
                    clips.Add(new(clip,Save(result,dir+clip.name+".anim")));
                }
                overrides.ApplyOverrides(clips);
                anim.runtimeAnimatorController=Save(overrides,Output+actor+".overrideController");
                clips[0].Value.SampleAnimation(model,0);
                return PrefabUtility.SaveAsPrefabAsset(model,Output+actor+".prefab");
            }
            finally { Object.DestroyImmediate(model); }
        }
    }
}
