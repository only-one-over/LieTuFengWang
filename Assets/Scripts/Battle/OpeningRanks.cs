using RiverMarch.Campaign;
using UnityEngine;

namespace RiverMarch.Battle
{
    // Count regulars and custom troops together. A slot never depends on the width of
    // the individual weapon, so two neighbouring files cannot slide into one another.
    internal sealed class OpeningRanks
    {
        private readonly int[] _counts = new int[3];
        private readonly int[] _placed = new int[3];
        private readonly float _front, _back;
        private int _columns, _horseColumns;
        private float _wing, _archerLine;

        public OpeningRanks(bool ally, float front)
        {
            _front = front;
            _back = ally ? -1f : 1f;
        }

        public void Count(Branch branch, int amount) => _counts[(int)branch] += amount;

        public void Arrange()
        {
            int foot = _counts[(int)Branch.Infantry];
            int bows = _counts[(int)Branch.Archer];
            int horses = _counts[(int)Branch.Cavalry];
            int center = foot + bows;
            _columns = Mathf.Clamp(Mathf.CeilToInt(Mathf.Sqrt((center > 0 ? center : horses) * 3.2f)), 6, 26);
            _archerLine = Mathf.CeilToInt((float)foot / _columns) * 2.15f;
            if (center == 0 || horses == 0) return;
            _horseColumns = Mathf.Clamp(Mathf.CeilToInt(Mathf.Sqrt(horses * .8f)), 1, 13);
            _wing = (Mathf.Min(_columns, Mathf.Max(foot, bows)) - 1) * 1.15f + 2.75f;
        }

        public Vector3 Next(Branch branch)
        {
            int index = _placed[(int)branch]++;
            float x, depth;
            if (branch == Branch.Cavalry && _horseColumns > 0)
            {
                int pair = index / 2;
                x = (_wing + (pair % _horseColumns) * 2.55f) * ((index & 1) == 0 ? -1f : 1f);
                depth = (pair / _horseColumns) * 3.12f;
            }
            else
            {
                int row = index / _columns;
                int width = Mathf.Min(_columns, _counts[(int)branch] - row * _columns);
                float spacing = branch == Branch.Cavalry ? 2.55f : 2.30f;
                x = (index % _columns - (width - 1) * .5f) * spacing;
                depth = row * (branch == Branch.Cavalry ? 3.12f : 2.15f);
                if (branch == Branch.Archer) depth += _archerLine;
            }
            float z = _front + _back * depth;
            return new Vector3(x, BattleTerrainHeight.SampleHeight(x, z), z);
        }
    }
}
