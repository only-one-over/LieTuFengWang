using System;
using RiverMarch.Campaign;
using RiverMarch.Mobile;
using UnityEngine;

namespace RiverMarch.Battle
{
    /// <summary>
    /// Pre-baked GPU BAT crowd bundle authored directly from the 10 ModularHero FieldUniforms
    /// (same skeleton, same silhouettes, same PolygonFantasyHero palettes & weapons as close-up soldiers).
    /// Saved at Assets/Resources/Soldiers/ModularBat/ModularHeroBatCatalog.asset.
    /// </summary>
    public sealed class ModularHeroBatCatalog : ScriptableObject
    {
        public const string ResourcePath = "Soldiers/ModularBat/ModularHeroBatCatalog";
        public const int StockCount = 10;

        public static readonly string[] StockNames =
        {
            "Foot",
            "Guard",
            "Pike",
            "Raider",
            "Vanguard",
            "Rider",
            "Knight",
            "Archer",
            "HorseArcher",
            "Marksman"
        };

        public Mesh[] stockMeshes = new Mesh[StockCount];
        public Material batMaterial;
        public TextAsset batBytes;
        public TextAsset batMetaJson;
        public Texture2D allyPalette;
        public Texture2D enemyPalette;
        public Texture2D kitKingdom;
        public Texture2D kitKnights;

        public bool IsValid =>
            batMaterial != null
            && batBytes != null
            && batMetaJson != null
            && stockMeshes != null
            && stockMeshes.Length >= StockCount
            && stockMeshes[0] != null;

        public static ModularHeroBatCatalog Load() => ResourceCache.Load<ModularHeroBatCatalog>(ResourcePath);

        public static int IndexForStockName(string stockName)
        {
            if (string.IsNullOrEmpty(stockName)) return 0;
            for (int i = 0; i < StockNames.Length; i++)
            {
                if (string.Equals(StockNames[i], stockName, StringComparison.Ordinal))
                    return i;
            }
            return 0;
        }

        public static int IndexForTroopKind(TroopKind kind) => IndexForStockName(FieldUniforms.Stock(kind));
    }
}
