using UnityEngine;

namespace RiverMarch.Battle
{
    public sealed partial class BattleLab : MonoBehaviour
    {
        private void Start() => OpenLab();
        partial void OpenLab();
    }
}
