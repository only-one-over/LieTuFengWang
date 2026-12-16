using UnityEngine;

namespace RiverMarch.Battle
{
    /// <summary>Subtle warm firelight flicker for iron war braziers (zero allocations).</summary>
    [RequireComponent(typeof(Light))]
    public sealed class BrazierFlicker : MonoBehaviour
    {
        [SerializeField] private float baseIntensity = 9.0f;
        [SerializeField] private float flickerAmp = 2.2f;
        [SerializeField] private float speed = 7.5f;

        private Light _light;
        private float _seed;

        private void Awake()
        {
            _light = GetComponent<Light>();
            _seed = transform.position.x * 1.73f + transform.position.z * 2.41f;
        }

        private void Update()
        {
            if (_light == null) return;
            float t = Time.time * speed + _seed;
            float wave = Mathf.Sin(t) * 0.55f + Mathf.Sin(t * 2.37f + 1.1f) * 0.30f + Mathf.Cos(t * 4.11f) * 0.15f;
            _light.intensity = baseIntensity + wave * flickerAmp;
        }
    }
}
