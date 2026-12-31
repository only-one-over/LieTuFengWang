using System.Collections.Generic;
using RiverMarch.Campaign;
using UnityEngine;

namespace RiverMarch.WorldMap
{
    // Small shapes that remain legible from the campaign camera. One shared mesh per settlement tier.
    internal sealed class SettlementScenery
    {
        private readonly Dictionary<SettlementKind, Mesh> _districts = new();
        private readonly List<Vector3> _vertices = new();
        private readonly List<Vector2> _uv = new();
        private readonly List<int> _indices = new();
        private Texture2D _palette;
        private Material _material;
        private Mesh _plots, _railings, _pennant;
        private Transform _roofTemplate;

        public void Initialize()
        {
            if (_material) return;
            var colors = new Color32[]
            {
                new(126,105,74,255), new(170,149,110,255), new(183,166,133,255), new(139,126,105,255),
                new(105,96,83,255), new(203,182,143,255), new(88,56,42,255), new(159,79,46,255),
                new(99,119,52,255), new(178,144,66,255), new(193,161,76,255), new(131,144,57,255)
            };
            _palette = new Texture2D(colors.Length, 1, TextureFormat.RGBA32, false)
                { name = "District colors", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            _palette.SetPixels32(colors);
            _palette.Apply(false, true);
            _material = new Material(Shader.Find("Universal Render Pipeline/Lit"))
                { name = "Map masonry and crops", enableInstancing = true };
            _material.SetTexture("_BaseMap", _palette);
            _material.SetFloat("_Smoothness", .08f);
            _roofTemplate = GameObject.Find("SM_Bld_Castle_Roof_Large_01")?.transform;
            DressBridges(GameObject.Find("WorldMapBridges")?.transform);
            DressFarms(GameObject.Find("WorldMapProps")?.transform);
        }

        public void Dispose()
        {
            foreach (var mesh in _districts.Values) Object.Destroy(mesh);
            Object.Destroy(_plots);
            Object.Destroy(_railings);
            Object.Destroy(_pennant);
            Object.Destroy(_material);
            Object.Destroy(_palette);
        }

        private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, int tint)
        {
            int i = _vertices.Count;
            _vertices.Add(a); _vertices.Add(b); _vertices.Add(c); _vertices.Add(d);
            var uv = new Vector2((tint + .5f) / _palette.width, .5f);
            for (int j = 0; j < 4; j++) _uv.Add(uv);
            _indices.Add(i); _indices.Add(i+1); _indices.Add(i+2);
            if (a == d) return;
            _indices.Add(i); _indices.Add(i+2); _indices.Add(i+3);
        }

        // Four-sided taper. Top and bottom widths differ on stone batter and tiled roofs.
        private void Block(Vector3 p, float width, float depth, float height, int tint, float taper = 1f)
        {
            Vector3 x = Vector3.right * (width * .5f), z = Vector3.forward * (depth * .5f);
            Vector3 top = p + Vector3.up * height;
            Vector3 a = top - (x+z)*taper, b = top + (z-x)*taper;
            Vector3 c = top + (x+z)*taper, d = top + (x-z)*taper;
            Quad(a, b, c, d, tint);
            Quad(p-x-z, p-x+z, b, a, tint);
            Quad(p-x+z, p+x+z, c, b, tint);
            Quad(p+x+z, p+x-z, d, c, tint);
            Quad(p+x-z, p-x-z, a, d, tint);
        }

        private Mesh Finish(string name)
        {
            var mesh = new Mesh { name = name };
            mesh.SetVertices(_vertices);
            mesh.SetUVs(0, _uv);
            mesh.SetTriangles(_indices, 0);
            mesh.RecalculateNormals();
            mesh.UploadMeshData(true);
            _vertices.Clear();
            _uv.Clear();
            _indices.Clear();
            return mesh;
        }

        private Mesh District(SettlementKind kind)
        {
            if (_districts.TryGetValue(kind, out var mesh)) return mesh;
            bool fort = kind is SettlementKind.City or SettlementKind.Castle;
            // Cut the corners so roads can reach the walls from oblique angles.
            Vector3 Corner(int i, float r, float y)
            {
                float a = (i + .5f) * (Mathf.PI * .25f);
                return new Vector3(Mathf.Sin(a) * r, y, Mathf.Cos(a) * r);
            }
            for (int i = 0; i < 8; i++)
            {
                var a = Corner(i, 1.01f, 0);
                var b = Corner(i + 1, 1.01f, 0);
                Quad(b, a, Corner(i, 1.12f, -.23f), Corner(i+1, 1.12f, -.23f), 0);
                Quad(Vector3.zero, a, b, Vector3.zero, i % 3 == 2 ? 1 : 2);
                if (!fort || i == 3) continue;
                var innerA = a * .925f;
                var innerB = b * .925f;
                var h = Vector3.up * .19f;
                Quad(a, b, b + h, a + h, 3);
                Quad(innerB, innerA, innerA + h, innerB + h, 4);
                Quad(a+h, b+h, innerB+h, innerA+h, 5);
                for (int j = 1; j < 6; j++)
                    Block(Vector3.Lerp(a, b, j / 6f) * .966f + h, .077f, .077f, .055f, 5);
            }
            if (fort)
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    Block(new Vector3(side*.272f, 0, -.89f), .295f, .12f, .215f, 3);
                    Block(new Vector3(side*.177f, 0, -.89f), .10f, .19f, .28f, 4);
                    Block(new Vector3(side*.81f, 0, -.33f), .20f, .2f, .33f, 3, .86f);
                    Block(new Vector3(side*.81f, .33f, -.33f), .275f, .275f, .14f, 7, .14f);
                }
                Block(new Vector3(0, .236f, -.89f), .48f, .205f, .06f, 6);
                Block(new Vector3(0, .296f, -.89f), .405f, .175f, .105f, 5);
                Block(new Vector3(0, .401f, -.89f), .59f, .285f, .132f, 7, .46f);
                Block(new Vector3(0, .532f, -.89f), .345f, .062f, .035f, 6);
            }
            mesh = Finish("Terrace " + kind);
            _districts.Add(kind, mesh);
            return mesh;
        }

        public void Dress(Transform city, SettlementKind kind, float radius)
        {
            var plinth = city.Find("Plinth");
            if (!plinth || !plinth.TryGetComponent<MeshFilter>(out var filter)) return;
            plinth.localPosition = Vector3.up * .083f;
            plinth.localScale = Vector3.one * radius;
            filter.sharedMesh = District(kind);
            plinth.GetComponent<Renderer>().sharedMaterial = _material;
            if (_roofTemplate && !city.Find("Tiled roofs")) DressRoofs(city, kind, radius);
        }

        // Several eastern prefabs contain an individual storey or eave. Size by the
        // original, unrotated mesh to avoid squashing a whole tower into its foundation.
        private void DressRoofs(Transform city, SettlementKind kind, float radius)
        {
            Transform tower = city.Find("SM_Bld_Castle_Base_Large_Windows_01");
            if (!tower && !city.Find("SM_Bld_House_Base_01")) return;
            var extras = new GameObject("Tiled roofs").transform;
            extras.SetParent(city, false);

            Transform CopyPart(Transform source)
            {
                var part = new GameObject(source.name);
                part.transform.SetParent(extras, false);
                part.AddComponent<MeshFilter>().sharedMesh = source.GetComponent<MeshFilter>().sharedMesh;
                part.AddComponent<MeshRenderer>().sharedMaterial = source.GetComponent<Renderer>().sharedMaterial;
                return part.transform;
            }

            void Fit(Transform part, Vector3 origin, float width, float height)
            {
                Bounds b = part.GetComponent<Renderer>().localBounds;
                float scale = width / Mathf.Max(.001f, b.size.x, b.size.z);
                part.localScale = new Vector3(scale, height / Mathf.Max(.001f, b.size.y), scale);
                part.localRotation = Quaternion.identity;
                part.localPosition = origin - Vector3.Scale(part.localScale, new Vector3(b.center.x, b.min.y, b.center.z));
            }

            if (tower)
            {
                var cap = city.Find("SM_Bld_Castle_Roof_Large_01");
                var p = new Vector3(0f, .07f, radius * .22f);
                int floors = kind == SettlementKind.City ? 3 : 2;
                for (int i = 0; i < floors; i++)
                {
                    float width = radius * (1.03f - i * .205f);
                    float h = radius * (.36f - .042f * i);
                    Fit(i == 0 ? tower : CopyPart(tower), p, width, h);
                    p.y += h - .025f;
                    Fit(i == 0 && cap ? cap : CopyPart(_roofTemplate), p, width * 1.2f, radius * .19f);
                    p.y += radius * .138f;
                }
            }
            foreach (Transform house in city)
            {
                if (house.name != "SM_Bld_House_Base_01") continue;
                float sign = Mathf.Sign(house.localPosition.x);
                var p = tower ? new Vector3(sign * .48f * radius, .07f, -.48f * radius)
                    : new Vector3(-.17f * radius, .07f, .04f * radius);
                float width = radius * (tower ? .36f : 1.04f);
                Fit(house, p, width, width * .58f);
                p.y += width * .54f;
                Fit(CopyPart(_roofTemplate), p, width * 1.19f, width * .34f);
            }
        }

        private void DressBridges(Transform bridges)
        {
            if (!bridges) return;
            // The walk decks extend 1.7 units into each bank. Only dress the exposed span.
            // A continuous underdeck also covers the short, curved eastern bridge modules.
            Block(new Vector3(0, -.15f, 0), 1.14f, 5.07f, .165f, 6);
            for (int i = -2; i <= 2; i++)
                Block(new Vector3(i * .219f, .013f, 0), .21f, 5.03f, .022f, 4);
            for (int side = -1; side <= 1; side += 2)
            {
                Block(new Vector3(side * .55f, .218f, 0), .083f, 5.05f, .066f, 6);
                for (int i = -3; i <= 3; i++)
                {
                    var p = new Vector3(side * .55f, -.12f, i * .82f);
                    Block(p, .115f, .092f, .49f, 6);
                    Block(p + Vector3.up * .49f, .15f, .111f, .081f, 5, .82f);
                    if (i % 2 == 0) Block(p - Vector3.up * .66f, .23f, .23f, .75f, 4, .7f);
                }
            }
            _railings = Finish("Bridge rail and piers");
            foreach (Transform span in bridges)
            {
                if (!span.name.StartsWith("BridgeWalkDeck_") || !span.TryGetComponent<BoxCollider>(out var bc)) continue;
                var rail = new GameObject("Railings");
                rail.transform.SetParent(span, false);
                rail.transform.localScale = new Vector3(1, 1, Mathf.Max(.4f, (bc.size.z - 3.4f) * .218f));
                rail.AddComponent<MeshFilter>().sharedMesh = _railings;
                rail.AddComponent<MeshRenderer>().sharedMaterial = _material;
            }
        }

        public Mesh Pennant()
        {
            if (_pennant) return _pennant;
            Vector3 Point(int i, int row)
            {
                float x = i * .2f;
                float y = (row - 1) * .31f - .08f * x + Mathf.Sin(i * 1.45f) * .035f;
                if (i == 5 && row == 1) x -= .19f;
                return new Vector3(x, y, Mathf.Sin(i * 1.35f) * .095f);
            }
            for (int i = 0; i < 5; i++)
            for (int j = 0; j < 2; j++)
            {
                var a = Point(i,j); var b = Point(i,j+1);
                var c = Point(i+1,j+1); var d = Point(i+1,j);
                Quad(a,b,c,d,0);
                Quad(d,c,b,a,0);
            }
            return _pennant = Finish("Swallowtail standard");
        }

        private void DressFarms(Transform props)
        {
            if (!props) return;
            if (!_plots)
            {
                Block(new Vector3(0,-.24f,0), 3.7f, 2.66f, .27f, 0, .96f);
                for (int i = 0; i < 12; i++)
                {
                    float x = (i - 5.5f)*.285f;
                    Block(new Vector3(x,.03f,-.63f), .273f, 1.08f, .09f, i < 5 ? 11 : 9, .92f);
                    Block(new Vector3(x,.03f,.61f), .273f, 1.18f, .1f, i < 8 ? 10 : 8, .92f);
                }
                _plots = Finish("Harvest strips");
            }
            foreach (Transform t in props)
            {
                if (!t.name.Contains("Wheat") || !t.TryGetComponent<MeshFilter>(out var filter)) continue;
                t.localScale = Vector3.one;
                filter.sharedMesh = _plots;
                t.GetComponent<Renderer>().sharedMaterial = _material;
            }
        }
    }
}
