using UnityEngine;

namespace RiverMarch.City
{
    // One bilinear texel per city cell, updated only when the road mesh changes.
    public sealed class CityGroundWear : MonoBehaviour
    {
        private Texture2D _mask;
        private Color32[] _pixels;

        public void Refresh(int dimension, RoadCellTier[] roads, bool[] buildings)
        {
            // Leave a clear border so the outer wall's shadow cannot stretch to the horizon.
            int size = dimension + 2;
            if (!_mask || _mask.width != size)
            {
                if (_mask) Destroy(_mask);
                _mask = new Texture2D(size, size, TextureFormat.RGBA32, false, true)
                {
                    name = "City road and foundation wear",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear
                };
                _pixels = new Color32[size * size];
                var properties = new MaterialPropertyBlock();
                var ground = GetComponent<MeshRenderer>();
                ground.GetPropertyBlock(properties);
                properties.SetTexture("_WearMap", _mask);
                properties.SetFloat("_WearScale", 1f / (CityBuildingCatalog.CellSize * size));
                ground.SetPropertyBlock(properties);
            }
            for (int z = 0; z < dimension; z++)
            for (int x = 0; x < dimension; x++)
            {
                int i = z * dimension + x;
                byte road = roads[i] == RoadCellTier.None ? (byte)0 : (byte)255;
                byte foundation = buildings[i] ? (byte)255 : (byte)0;
                _pixels[(z + 1) * size + x + 1] = new Color32(road, foundation, 0, 255);
            }
            _mask.SetPixels32(_pixels);
            _mask.Apply(false);
        }

        private void OnDestroy()
        {
            if (_mask) Destroy(_mask);
        }
    }
}
