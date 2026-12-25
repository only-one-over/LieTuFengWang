using UnityEngine;

namespace RiverMarch.WorldMap
{
    /// <summary>
    /// Module 3: Lightweight local dynamic ripple array driver (8 concurrent ripples, zero GPU simulation!).
    /// Pushes global _RipplePoints[8] & _RippleCount so SRP Batcher stays 100% intact on the shared water material.
    /// Call WorldMapRippleController.SpawnRipple(worldXZ, strength) when armies cross bridges or ships dock.
    /// </summary>
    public sealed class WorldMapRippleController : MonoBehaviour
    {
        private const int MaxRipples = 8;
        private static readonly int IdPoints = Shader.PropertyToID("_RipplePoints");
        private static readonly int IdCount = Shader.PropertyToID("_RippleCount");

        private static readonly Vector4[] Points = new Vector4[MaxRipples];
        private static int WriteIndex;
        private static bool Dirty = true;

        private float _demoTimer;

        private void Awake()
        {
            ClearAll();
            // Seed a couple of gentle harbor ripples so docked boats look alive right on frame 1
            SpawnRipple(new Vector2(28.5f, 8.2f), 0.7f);
            Push();
        }

        private void Update()
        {
            // Keep subtle periodic ambiance ripple checks inexpensive
            if (Dirty) Push();
            _demoTimer += Time.deltaTime;
            if (_demoTimer > 2.8f)
            {
                _demoTimer = 0f;
                Push();
            }
        }

        public static void ClearAll()
        {
            for (int i = 0; i < MaxRipples; i++) Points[i] = new Vector4(0f, 0f, -999f, 0f);
            WriteIndex = 0;
            Dirty = true;
        }

        public static void SpawnRipple(Vector2 worldXZ, float strength = 1.0f)
        {
            Points[WriteIndex] = new Vector4(worldXZ.x, worldXZ.y, Time.time, Mathf.Clamp01(strength));
            WriteIndex = (WriteIndex + 1) % MaxRipples;
            Dirty = true;
        }

        private static void Push()
        {
            Shader.SetGlobalVectorArray(IdPoints, Points);
            Shader.SetGlobalInt(IdCount, MaxRipples);
            Dirty = false;
        }
    }
}
