using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using NUnit.Framework;
using RiverMarch.Battle;
using RiverMarch.Campaign;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.TestTools;

namespace RiverMarch.Tests
{
    public sealed class Siege492StressPlayModeTests
    {
        [UnityTest]
        public IEnumerator Siege492_DistanceBands_RammerUnobstructed_And_PerfCapture()
        {
            var plan = new LabPlan
            {
                map = BattleFieldKind.Siege,
                citySiegeSim = true,
                blue = Roster.Create(392, 0, 100), // 492 attackers!
                red = Roster.Create(40, 0, 20)
            };
            plan.Launch();
            yield return null;
            yield return null;
            yield return null;

            var slice = Object.FindAnyObjectByType<BattleVerticalSlice>();
            Assert.IsNotNull(slice);
            Assert.IsNotNull(slice.ActiveCitySiege);

            GameObject ramGo = slice.GetSiegeEngineObject("rammer");
            Assert.IsNotNull(ramGo);
            float startRamZ = ramGo.transform.position.z;

            // Start battle & tick 90 live frames measuring frame time + Unity ProfilerRecorder breakdown!
            slice.Tactical?.StartFighting();
            Time.timeScale = 1f;

            // Warm up 10 frames so one-time shader/spawn costs don't skew steady-state profile
            for (int w = 0; w < 10; w++) yield return null;

            using var recMain = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread", 128);
            using var recScriptUpdate = ProfilerRecorder.StartNew(ProfilerCategory.Scripts, "Update.ScriptRunBehaviourUpdate", 128);
            using var recLateUpdate = ProfilerRecorder.StartNew(ProfilerCategory.Scripts, "PreLateUpdate.ScriptRunBehaviourLateUpdate", 128);
            using var recAnimBegin = ProfilerRecorder.StartNew(ProfilerCategory.Animation, "PreLateUpdate.DirectorUpdateAnimationBegin", 128);
            using var recAnimEnd = ProfilerRecorder.StartNew(ProfilerCategory.Animation, "PreLateUpdate.DirectorUpdateAnimationEnd", 128);
            using var recGcAlloc = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame", 128);

            const int frames = 90;
            var frameTimesMs = new double[frames];
            var frameSw = new Stopwatch();
            var sw = Stopwatch.StartNew();
            for (int f = 0; f < frames; f++)
            {
                frameSw.Restart();
                yield return null;
                frameSw.Stop();
                frameTimesMs[f] = frameSw.Elapsed.TotalMilliseconds;
            }
            sw.Stop();

            System.Array.Sort(frameTimesMs);
            double p50Ms = frameTimesMs[frames / 2];
            double p95Ms = frameTimesMs[(int)(frames * 0.95)];
            double maxMs = frameTimesMs[frames - 1];

            double avgMs = sw.Elapsed.TotalMilliseconds / frames;
            double fps = avgMs > 0.01 ? 1000.0 / avgMs : 0.0;
            float endRamZ = ramGo.transform.position.z;
            float ramMoved = endRamZ - startRamZ;

            var alloc = slice.RoleAllocator;
            var crowd = slice.Crowd;
            int totalSoldiers = slice.AllSoldiers.Count;
            int humanoidCount = 0, activeAnimCount = 0, smrVisibleCount = 0, smrTotalCount = 0;
            for (int i = 0; i < totalSoldiers; i++)
            {
                var s = slice.AllSoldiers[i];
                if (s == null || !s.gameObject.activeInHierarchy) continue;
                var anim = s.GetComponentInChildren<Animator>(false);
                if (anim != null)
                {
                    if (anim.isHuman) humanoidCount++;
                    if (anim.enabled) activeAnimCount++;
                }
                var smrs = s.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                smrTotalCount += smrs.Length;
                for (int r = 0; r < smrs.Length; r++)
                    if (smrs[r].isVisible) smrVisibleCount++;
            }

            UnityEngine.Debug.Log($"[Siege492] frames={frames}, avgMs={avgMs:F2}ms, p50={p50Ms:F2}ms, p95={p95Ms:F2}ms, max={maxMs:F2}ms, approxFPS={fps:F1}, ramStartZ={startRamZ:F2}, ramEndZ={endRamZ:F2}, ramDelta={ramMoved:F2}m, innerReady={alloc.ActiveRammerInnerReady}, outerAlive={alloc.ActiveRammerOuterAlive}, archers={alloc.ArcherCount}, reserve={alloc.ReserveCount}, released={alloc.ReserveReleased}");
            if (crowd != null)
            {
                UnityEngine.Debug.Log($"[Siege492-Nav] plane={crowd.OrcaPlane}, agents={crowd.ActiveOrcaAgentCount}, obst={crowd.ActiveOrcaObstacleCount}, flowValid={crowd.FlowField?.HasValidField}, orcaMs={crowd.LastOrcaMs:F3}ms, flowMs={crowd.LastFlowFieldMs:F3}ms, hashMs={crowd.LastSpatialHashMs:F3}ms, totalNavMs={crowd.LastTotalNavAvoidMs:F3}ms, skinned={crowd.SkinnedCount}, bat={crowd.BatCount}, shadows={crowd.ShadowCount}");
            }
            UnityEngine.Debug.Log(
                $"[Siege492-Profile] Main={AvgMs(recMain):F2}ms | ScriptUpdate={AvgMs(recScriptUpdate):F2}ms | LateUpdate={AvgMs(recLateUpdate):F2}ms | " +
                $"Anim={AvgMs(recAnimBegin) + AvgMs(recAnimEnd):F2}ms | GC={AvgVal(recGcAlloc) / 1024.0:F1}KB/f | " +
                $"Soldiers={totalSoldiers} (Humanoid={humanoidCount}, ActiveAnim={activeAnimCount}, SMR={smrTotalCount}) | " +
                $"WallBoxes={BattleTerrainHeight.WallBoxes.Count}, BldgBoxes={BattleTerrainHeight.BuildingBoxes.Count}, Decks={BattleTerrainHeight.WallDecks.Count}");

            // Capture crisp elevated overview showing Band 1 (Rammer/Tower/Ladder) + Band 2 (Archers) + Band 3 (Reserve Phalanxes)!
            // Measure EXACT single-frame GPU stats (1 yield return null per render so ProfilerRecorder resets cleanly each frame!).
            Camera cam = Camera.main;
            if (cam != null)
            {
                var playResult = new string[1];
                yield return MeasureCameraGpuSingleFrame(cam, crowd, null, playResult);
                UnityEngine.Debug.Log($"[Siege492-GPU-PlayCam] {playResult[0]}");

                Vector3 oldP = cam.transform.position; Quaternion oldR = cam.transform.rotation;
                if (slice.Hero != null) slice.Hero.ExternalCameraOverride = true;
                cam.transform.position = new Vector3(-48f, 52f, -148f);
                cam.transform.LookAt(new Vector3(0f, 2f, -104f));
                var overResult = new string[1];
                yield return MeasureCameraGpuSingleFrame(cam, crowd, "verify_siege_492_bands.png", overResult);
                UnityEngine.Debug.Log($"[Siege492-GPU-Overview] {overResult[0]}");
                if (slice.Hero != null) slice.Hero.ExternalCameraOverride = false;
                cam.transform.SetPositionAndRotation(oldP, oldR);
            }

            // Audit Soldier Renderers: MPB count (breaks URP SRP Batcher!), unique materials, shadow casters
            int totalSoldierRenderers = 0, mpbCount = 0, shadowCastRenderers = 0, uniqueMatCount = 0;
            var uniqueMats = new HashSet<Material>();
            var uniqueShaders = new HashSet<string>();
            for (int i = 0; i < totalSoldiers; i++)
            {
                var s = slice.AllSoldiers[i];
                if (s == null || !s.gameObject.activeInHierarchy) continue;
                var rends = s.GetComponentsInChildren<Renderer>(false);
                for (int r = 0; r < rends.Length; r++)
                {
                    var rend = rends[r];
                    if (rend is TrailRenderer) continue;
                    totalSoldierRenderers++;
                    if (rend.HasPropertyBlock()) mpbCount++;
                    if (rend.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off) shadowCastRenderers++;
                    var sms = rend.sharedMaterials;
                    for (int m = 0; m < sms.Length; m++)
                    {
                        if (sms[m] != null)
                        {
                            uniqueMats.Add(sms[m]);
                            if (sms[m].shader != null) uniqueShaders.Add(sms[m].shader.name);
                        }
                    }
                }
            }
            uniqueMatCount = uniqueMats.Count;
            UnityEngine.Debug.Log(
                $"[Siege492-GPU-Audit] SoldierRenderers={totalSoldierRenderers} | WithMPB(SRPBatcherBroken)={mpbCount} | " +
                $"ShadowCasters={shadowCastRenderers} | UniqueMats={uniqueMatCount} | UniqueShaders={uniqueShaders.Count} ({string.Join(", ", uniqueShaders)}) | " +
                $"SRPBatcherEnabled={UnityEngine.Rendering.GraphicsSettings.useScriptableRenderPipelineBatching}");

            // Scene-wide active Renderer breakdown by top-level root (pinpoints non-soldier DrawCalls & ShadowCasters!)
            var allRends = Object.FindObjectsByType<Renderer>();
            var byRoot = new Dictionary<string, (int count, int shadows, int mpb, int nonReadable)>();
            for (int i = 0; i < allRends.Length; i++)
            {
                var r = allRends[i];
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                Transform t = r.transform;
                string grp = t.root != null ? t.root.name : r.name;
                if (t.parent != null && t.root != null && t.parent != t.root && t.root.name.Contains("City"))
                    grp = t.root.name + "/" + t.parent.name;
                else if (grp.StartsWith("Ally_") || grp.StartsWith("Enemy_") || grp.StartsWith("CityReinforce_"))
                    grp = "<Soldiers>";
                byRoot.TryGetValue(grp, out var cur);
                cur.count++;
                if (r.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off) cur.shadows++;
                if (r.HasPropertyBlock()) cur.mpb++;
                if (r is MeshRenderer && r.TryGetComponent<MeshFilter>(out var mf) && mf.sharedMesh != null && !mf.sharedMesh.isReadable) cur.nonReadable++;
                byRoot[grp] = cur;
            }
            var sortedRoots = new List<KeyValuePair<string, (int count, int shadows, int mpb, int nonReadable)>>(byRoot);
            sortedRoots.Sort((a, b) => b.Value.count.CompareTo(a.Value.count));
            var sb = new System.Text.StringBuilder("[Siege492-SceneRenderers] TotalActive=").Append(allRends.Length).Append(" | Top: ");
            for (int i = 0; i < Mathf.Min(12, sortedRoots.Count); i++)
            {
                var kv = sortedRoots[i];
                sb.Append($"{kv.Key}(r={kv.Value.count},sh={kv.Value.shadows},mpb={kv.Value.mpb},noRead={kv.Value.nonReadable}) ");
            }
            UnityEngine.Debug.Log(sb.ToString());

            Assert.Greater(ramMoved, 0.25f, "Siege_Rammer must advance unobstructed toward the gate (not buried by allies!).");
            Assert.Greater(alloc.ArcherCount, 50, "Band 2 archers must be deployed cleanly.");
            Assert.Greater(alloc.ReserveCount, 250, "Band 3 reserve infantry phalanxes must stay neatly staged behind.");
        }

        private static double AvgMs(ProfilerRecorder r) => r.Valid && r.Count > 0 ? AvgVal(r) * 1e-6 : -1.0;

        private static double AvgVal(ProfilerRecorder r)
        {
            if (!r.Valid || r.Count == 0) return -1.0;
            int count = r.Count;
            double sum = 0;
            for (int i = 0; i < count; i++) sum += r.GetSample(i).Value;
            return sum / count;
        }

        private static IEnumerator MeasureCameraGpuSingleFrame(Camera cam, SoldierCrowdManager crowd, string saveFileName, string[] outSummary)
        {
            const int w = 1280, h = 720;
            const int sampleFrames = 3;
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var prevRt = cam.targetTexture;
            var prevActive = RenderTexture.active;
            cam.targetTexture = rt;

            // Warm-up frame (queue GPU BAT & blob shadows explicitly before manual cam.Render)
            yield return null;
            if (crowd != null) { crowd.PrepareBatches(); crowd.RenderAll(cam); }
            cam.Render();

            using var recDraws = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count", 16);
            using var recSetPass = ProfilerRecorder.StartNew(ProfilerCategory.Render, "SetPass Calls Count", 16);
            using var recBatches = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Batches Count", 16);
            using var recTris = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count", 16);
            using var recVerts = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Vertices Count", 16);
            using var recShadows = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Shadow Casters Count", 16);
            using var recInstDraws = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Instanced Batched Draw Calls Count", 16);
            using var recStaticDraws = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Static Batched Draw Calls Count", 16);

            long sumDraws = 0, sumSetPass = 0, sumBatches = 0, sumTris = 0, sumVerts = 0, sumShadows = 0, sumInst = 0, sumStatic = 0;
            double sumRenderMs = 0;
            var rsw = new Stopwatch();
            for (int i = 0; i < sampleFrames; i++)
            {
                yield return null; // fresh Unity frame -> ProfilerRecorder counters reset cleanly to 0!
                long d0 = recDraws.CurrentValue, sp0 = recSetPass.CurrentValue, b0 = recBatches.CurrentValue;
                long t0 = recTris.CurrentValue, v0 = recVerts.CurrentValue, sh0 = recShadows.CurrentValue;
                long in0 = recInstDraws.CurrentValue, st0 = recStaticDraws.CurrentValue;
                if (crowd != null) { crowd.PrepareBatches(); crowd.RenderAll(cam); }
                rsw.Restart();
                cam.Render();
                rsw.Stop();
                sumRenderMs += rsw.Elapsed.TotalMilliseconds;
                sumDraws += recDraws.CurrentValue - d0;
                sumSetPass += recSetPass.CurrentValue - sp0;
                sumBatches += recBatches.CurrentValue - b0;
                sumTris += recTris.CurrentValue - t0;
                sumVerts += recVerts.CurrentValue - v0;
                sumShadows += recShadows.CurrentValue - sh0;
                sumInst += recInstDraws.CurrentValue - in0;
                sumStatic += recStaticDraws.CurrentValue - st0;
            }

            if (!string.IsNullOrEmpty(saveFileName))
            {
                var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                tex.Apply();
                File.WriteAllBytes(Path.Combine(Directory.GetCurrentDirectory(), saveFileName), tex.EncodeToPNG());
                Object.Destroy(tex);
            }

            cam.targetTexture = prevRt;
            RenderTexture.active = prevActive;
            rt.Release();
            Object.Destroy(rt);

            outSummary[0] = $"renderAvgMs={sumRenderMs / sampleFrames:F2}ms | DrawCalls={sumDraws / sampleFrames} | Batches={sumBatches / sampleFrames} | " +
                            $"SetPass={sumSetPass / sampleFrames} | Tris={sumTris / sampleFrames:N0} | Verts={sumVerts / sampleFrames:N0} | " +
                            $"ShadowCasters={sumShadows / sampleFrames} | StaticDraws={sumStatic / sampleFrames} | InstDraws={sumInst / sampleFrames}";
        }
    }
}
