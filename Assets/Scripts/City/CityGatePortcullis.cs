using UnityEngine;

namespace RiverMarch.City
{
    /// <summary>
    /// Controls the heavy castle doors mounted inside a city gatehouse archway.
    /// Supports hinged double-leaf swinging doors (swinging cleanly inward along the
    /// side tower walls so nothing ever protrudes through the 6m bridge deck above),
    /// with fallback vertical-lift portcullis support if hinges are not configured.
    /// </summary>
    public sealed class CityGatePortcullis : MonoBehaviour
    {
        [SerializeField] private Transform gateLeaf;
        [SerializeField] private Transform leftDoorPivot;
        [SerializeField] private Transform rightDoorPivot;
        [SerializeField] private float closedLocalY;
        [SerializeField] private float openLiftHeight = 4.5f;
        [SerializeField] private float liftSpeed = 4.8f;
        [SerializeField] private float openSwingAngle = 104f;
        [SerializeField] private float swingSpeed = 160f;

        public bool IsOpen { get; private set; }
        public bool IsBroken { get; private set; }
        public bool BlocksEnemy => !IsOpen && !IsBroken;

        private float _targetY;
        private float _currentAngle;
        private float _targetAngle;

        public void Configure(Transform leaf, float closedY, float liftHeight, bool startOpen = false)
        {
            gateLeaf = leaf;
            leftDoorPivot = null;
            rightDoorPivot = null;
            closedLocalY = closedY;
            openLiftHeight = liftHeight;
            SetOpen(startOpen, instant: true);
        }

        public void ConfigureDoubleDoors(Transform leafRoot, Transform leftPivot, Transform rightPivot, float openAngle = 104f, bool startOpen = false)
        {
            gateLeaf = leafRoot;
            leftDoorPivot = leftPivot;
            rightDoorPivot = rightPivot;
            openSwingAngle = openAngle;
            SetOpen(startOpen, instant: true);
        }

        public void SetOpen(bool open, bool instant = false)
        {
            if (IsBroken) return;
            IsOpen = open;
            if (leftDoorPivot != null && rightDoorPivot != null)
            {
                _targetAngle = open ? openSwingAngle : 0f;
                if (instant)
                {
                    _currentAngle = _targetAngle;
                    ApplyDoorAngles();
                }
                return;
            }
            _targetY = closedLocalY + (open ? openLiftHeight : 0f);
            if (instant && gateLeaf != null)
            {
                Vector3 p = gateLeaf.localPosition;
                p.y = _targetY;
                gateLeaf.localPosition = p;
            }
        }

        public void SetBroken()
        {
            IsBroken = true;
            IsOpen = true;
            if (gateLeaf != null) gateLeaf.gameObject.SetActive(false);
        }

        private void ApplyDoorAngles()
        {
            if (leftDoorPivot != null)
                leftDoorPivot.localRotation = Quaternion.Euler(0f, -_currentAngle, 0f);
            if (rightDoorPivot != null)
                rightDoorPivot.localRotation = Quaternion.Euler(0f, _currentAngle, 0f);
        }

        private void Update()
        {
            if (IsBroken) return;
            if (leftDoorPivot != null && rightDoorPivot != null)
            {
                if (Mathf.Abs(_currentAngle - _targetAngle) <= 0.05f) return;
                _currentAngle = Mathf.MoveTowards(_currentAngle, _targetAngle, swingSpeed * Time.deltaTime);
                ApplyDoorAngles();
                return;
            }
            if (gateLeaf == null) return;
            Vector3 p = gateLeaf.localPosition;
            if (Mathf.Abs(p.y - _targetY) <= 0.005f) return;
            p.y = Mathf.MoveTowards(p.y, _targetY, liftSpeed * Time.deltaTime);
            gateLeaf.localPosition = p;
        }
    }
}
