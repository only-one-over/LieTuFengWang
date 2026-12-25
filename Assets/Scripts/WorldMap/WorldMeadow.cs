using System.Collections.Generic;
using RiverMarch.Campaign;
using UnityEngine;
using UnityEngine.Rendering;

namespace RiverMarch.WorldMap
{
    // Use only the original crossed canopy cards, low bushes and small outcrops at campaign scale.
    internal sealed class WorldMeadow
    {
        const string Folder = "WorldMeadow/";
        readonly List<(Mesh mesh, Material material, Matrix4x4[] poses)> batches = new();
        readonly List<Material> materials = new();
        readonly System.Random random = new(40118);
        float Roll() => (float)random.NextDouble();

        public bool Build(CampaignState state, MeshCollider ground)
        {
            var shader = Resources.Load<Shader>(Folder + "Canopy");
            if (!ground || !shader || !shader.isSupported || !SystemInfo.supportsInstancing) return false;
            string[] models = { "Tree_Meadow_01", "Tree_Meadow_02", "Tree_Birch_01", "Bush_02", "Rock_01" };
            string[] textures = { "treeMeadow_01", "treeMeadow_02", "treeBirch_01", "leafPatch_01", null };
            var meshes = new Mesh[models.Length];
            var placements = new List<Matrix4x4>[models.Length];
            for (int i = 0; i < models.Length; i++)
            {
                var source = Resources.Load<GameObject>(Folder + models[i]);
                if (!source) return false;
                var filter = source.GetComponentInChildren<MeshFilter>(true);
                if (!filter || !filter.sharedMesh) return false;
                meshes[i] = filter.sharedMesh;
                var tex = textures[i] == null ? null : Resources.Load<Texture2D>(Folder + textures[i]);
                if (i != 4 && !tex) return false;
                var mat = new Material(shader) { enableInstancing = true };
                if (tex) mat.SetTexture("_BaseMap", tex);
                mat.SetFloat("_Kind", i);
                materials.Add(mat);
                placements[i] = new List<Matrix4x4>();
            }

            for (int row = 0; row < 72; row++)
            for (int col = 0; col < 128; col++)
            {
                float x = (col + .12f + Roll() * .76f) * 10f;
                float y = (row + .12f + Roll() * .76f) * 10f;
                float bank = CampaignReliefMath.WaterSdf(x, y);
                if (bank < 6 || CampaignReliefMath.RoadDistance(state,x,y) < 12 || CloseToTown(state,x,y)) continue;
                float wood = CampaignReliefMath.Woodland(x,y);
                var ray = new Ray(new Vector3(CampaignReliefMath.ToWorldX(x), 32, CampaignReliefMath.ToWorldZ(y)), Vector3.down);
                if (!ground.Raycast(ray, out var hit, 32) || hit.point.y < .32f) continue;
                int kind;
                float height;
                if (hit.normal.y < .86f || hit.point.y > 2.25f)
                {
                    if (Roll() > .23f || hit.point.y > 3.85f) continue;
                    kind = 4;
                    height = .25f + Roll() * .49f;
                }
                else if (wood > .18f && Roll() < Mathf.Lerp(.24f,.86f,wood * .54f))
                {
                    bool birch = bank < 26 || Mathf.PerlinNoise(x * .012f, y * .012f) > .59f;
                    kind = birch ? 2 : Roll() < .5f ? 0 : 1;
                    height = (.78f + Roll() * .68f) * (bank < 18 ? .78f : 1f);
                }
                else
                {
                    if (placements[3].Count >= 240 || Roll() > (bank < 22 ? .32f : .033f)) continue;
                    kind = 3;
                    height = .22f + .25f * Roll();
                }
                Bounds bounds = meshes[kind].bounds;
                float scale = height / Mathf.Max(.001f, bounds.size.y);
                var pos = hit.point;
                pos.y -= bounds.min.y * scale + height * (kind == 4 ? .34f : .13f);
                placements[kind].Add(Matrix4x4.TRS(pos, Quaternion.Euler(0, Roll()*360, 0), Vector3.one * scale));
            }
            for (int i = 0; i < meshes.Length; i++)
            {
                var list = placements[i];
                for (int j = 0; j < list.Count; j += 256)
                    batches.Add((meshes[i], materials[i], list.GetRange(j, Mathf.Min(256,list.Count-j)).ToArray()));
            }
            return batches.Count > 0;
        }

        static bool CloseToTown(CampaignState state, float x, float y)
        {
            foreach (var city in state.cities)
                if (CampaignRules.Distance(x,y,city.x,city.y) < 49f) return true;
            return false;
        }

        public void Draw(Camera camera)
        {
            if (!camera) return;
            foreach (var batch in batches)
                Graphics.DrawMeshInstanced(batch.mesh, 0, batch.material, batch.poses, batch.poses.Length,
                    null, ShadowCastingMode.Off, false, 0, camera, LightProbeUsage.Off);
        }

        public void Dispose()
        {
            foreach (var material in materials) Object.Destroy(material);
            materials.Clear();
            batches.Clear();
        }
    }
}
