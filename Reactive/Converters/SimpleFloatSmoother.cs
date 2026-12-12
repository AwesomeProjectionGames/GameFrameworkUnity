using UnityEngine;

namespace UnityGameFrameworkImplementations.Reactive
{
    /// <summary>
    /// A Unity component that smoothly interpolates a float value over time.
    /// It observes changes from a source and exposes the smoothed value for effect systems.
    /// </summary>
    public class SimpleFloatSmoother : ValueConverter<float>
    {
        [Tooltip("Interpolation speed used to smooth the incoming float value toward its target.")]
        [SerializeField] private float smoothingSpeed = 5f;

        [Tooltip("Curve evaluated on the smoothed value before notifying observers (linear by default).")]
        [SerializeField] private AnimationCurve evaluationCurve = AnimationCurve.Linear(0f, 0f, 1f, 1f);

        private float _rawValue;
        private float _targetValue;

        protected override void OnObservedValueChanged(float newValue)
        {
            _targetValue = newValue;
        }

        private void Update()
        {
            if (Mathf.Approximately(_rawValue, _targetValue))
                return;

            _rawValue = Mathf.Lerp(_rawValue, _targetValue, Time.deltaTime * smoothingSpeed);
            if (Mathf.Approximately(_rawValue, _targetValue))
            {
                _rawValue = _targetValue;
            }

            float evaluated = evaluationCurve != null ? evaluationCurve.Evaluate(_rawValue) : _rawValue;
            SetValue(evaluated);
        }
    }
}