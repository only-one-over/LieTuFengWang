using UnityEngine;

namespace RiverMarch.Battle
{
    /// <summary>
    /// Synchronizes global golden-hour directional height fog and drifting cloud shadow uniforms
    /// across Edit Mode cold-boot and Play Mode.
    /// </summary>
    [ExecuteAlways]
    public sealed class BattlefieldAtmosphere : MonoBehaviour
    {
        private static readonly int IdFogCool = Shader.PropertyToID("_AtmoFogCool");
        private static readonly int IdFogWarm = Shader.PropertyToID("_AtmoFogWarm");
        private static readonly int IdFogParams = Shader.PropertyToID("_AtmoFogParams");
        private static readonly int IdSunDir = Shader.PropertyToID("_AtmoSunDir");
        private static readonly int IdCloudParams = Shader.PropertyToID("_AtmoCloudParams");

        [SerializeField] private Color fogCool = new(0.56f, 0.78f, 0.98f, 1f);
        [SerializeField] private Color fogWarm = new(1.00f, 0.90f, 0.82f, 1f);
        [SerializeField] private float fogDensity = 0.0026f;
        [SerializeField] private float fogHeightBase = 4.0f;
        [SerializeField] private float fogHeightFalloff = 0.028f;
        [Range(0f, 0.95f)] [SerializeField] private float fogMaxOpacity = 0.78f;
        [SerializeField] private float cloudScale = 0.045f;
        [SerializeField] private float cloudSpeed = 0.085f;
        [Range(0f, 0.45f)] [SerializeField] private float cloudStrength = 0.15f;

        public void Configure(float density, float maxOpacity, float clouds)
        {
            fogDensity = density;
            fogMaxOpacity = maxOpacity;
            cloudStrength = clouds;
            Apply();
        }

        private void OnEnable() => Apply();
        private void OnValidate() => Apply();

        public void Apply()
        {
            Shader.SetGlobalVector(IdFogCool, new Vector4(fogCool.linear.r, fogCool.linear.g, fogCool.linear.b, 1f));
            Shader.SetGlobalVector(IdFogWarm, new Vector4(fogWarm.linear.r, fogWarm.linear.g, fogWarm.linear.b, 1f));
            Shader.SetGlobalVector(IdFogParams, new Vector4(fogDensity, fogHeightBase, fogHeightFalloff, fogMaxOpacity));
            Shader.SetGlobalVector(IdCloudParams, new Vector4(cloudScale, cloudSpeed, cloudStrength, 0f));

            Light sun = RenderSettings.sun;
            Vector3 toSun = sun != null ? -sun.transform.forward : new Vector3(0.64f, 0.44f, -0.62f).normalized;
            Shader.SetGlobalVector(IdSunDir, new Vector4(toSun.x, toSun.y, toSun.z, 0f));
        }
    }
}
