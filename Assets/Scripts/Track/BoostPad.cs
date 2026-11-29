using UnityEngine;

namespace RacingGame
{
    /// <summary>
    /// On-track glowing chevron strip that grants an instant speed burst and refills nitro.
    /// </summary>
    public class BoostPad : MonoBehaviour
    {
        public float SpeedBoostImpulse = 16f;
        public float NitroGrant = 30f;
        public float CooldownPerCar = 1.2f;

        private readonly System.Collections.Generic.Dictionary<ArcadeCarController, float> _lastTriggerTimes =
            new System.Collections.Generic.Dictionary<ArcadeCarController, float>();

        private Renderer[] _arrowRenderers;
        private MaterialPropertyBlock _mpb;

        private static readonly int BaseColorProp = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorProp = Shader.PropertyToID("_Color");
        private static readonly int EmissionColorProp = Shader.PropertyToID("_EmissionColor");

        private void Awake()
        {
            _arrowRenderers = GetComponentsInChildren<Renderer>();
            if (_mpb == null) _mpb = new MaterialPropertyBlock();
        }

        private void Update()
        {
            if (_arrowRenderers == null || _arrowRenderers.Length == 0)
            {
                _arrowRenderers = GetComponentsInChildren<Renderer>();
                if (_arrowRenderers == null || _arrowRenderers.Length == 0) return;
            }
            if (_mpb == null) _mpb = new MaterialPropertyBlock();

            // Smooth forward-chasing neon pulse across the chevron arrow meshes (1 -> 2 -> 3 -> 4)
            float t = Time.time * 3.0f;
            for (int i = 0; i < _arrowRenderers.Length; i++)
            {
                var r = _arrowRenderers[i];
                if (r == null) continue;

                float wave = 0.5f + 0.5f * Mathf.Sin(t * Mathf.PI - i * 1.15f);
                float pulse = wave * wave;
                Color baseCol = Color.Lerp(new Color(0.14f, 0.72f, 0.85f, 1f), new Color(0.68f, 1.0f, 1.0f, 1f), pulse);
                Color emCol = Color.Lerp(new Color(0.08f, 0.65f, 0.85f, 1f), new Color(0.35f, 2.4f, 2.8f, 1f), pulse);

                r.GetPropertyBlock(_mpb);
                _mpb.SetColor(BaseColorProp, baseCol);
                _mpb.SetColor(ColorProp, baseCol);
                _mpb.SetColor(EmissionColorProp, emCol);
                r.SetPropertyBlock(_mpb);
            }
        }

        private void OnTriggerEnter(Collider other)
        {
            var car = other.GetComponentInParent<ArcadeCarController>();
            if (car == null) return;

            if (_lastTriggerTimes.TryGetValue(car, out float lastTime) && Time.time - lastTime < CooldownPerCar)
                return;

            _lastTriggerTimes[car] = Time.time;
            car.TriggerBoostPad(SpeedBoostImpulse, NitroGrant);
        }
    }
}
