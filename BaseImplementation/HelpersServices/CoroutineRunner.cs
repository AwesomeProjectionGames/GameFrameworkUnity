using System;
using System.Collections;
using UnityEngine;
using UnityGameFrameworkImplementations.Core;

/// <summary>
/// Utility MonoBehaviour for running coroutines with cancellation support and completion callbacks.
/// </summary>
public class CoroutineRunner : MonoBehaviour
{
    /// <summary>
    /// Represents a running coroutine and allows aborting it.
    /// </summary>
    public class Handle
    {
        private Action _stop;

        internal Handle(Action stop) => _stop = stop;

        /// <summary>
        /// Stops the coroutine if it is still running and invokes the completion callback with <c>aborted = true</c>.
        /// </summary>
        public void Stop()
        {
            _stop?.Invoke();
            _stop = null;
        }
    }

    /// <summary>
    /// Starts a coroutine and invokes <paramref name="onComplete"/> when it finishes or is aborted.
    /// </summary>
    /// <param name="routine">The coroutine to execute.</param>
    /// <param name="onComplete">Optional callback invoked on completion. Receives <c>true</c> if aborted, <c>false</c> if finished normally.</param>
    /// <returns>A <see cref="Handle"/> that can be used to abort the coroutine.</returns>
    public Handle Run(IEnumerator routine, Action<bool> onComplete = null)
    {
        Coroutine co = null;
        bool done = false;

        void Finish(bool aborted)
        {
            if (done) return;
            done = true;
            if (aborted && co != null && this != null) StopCoroutine(co);
            onComplete?.Invoke(aborted);
        }

        IEnumerator Wrap()
        {
            while (routine.MoveNext()) yield return routine.Current;
            Finish(false);
        }

        co = StartCoroutine(Wrap());
        return new Handle(() => Finish(true));
    }

    /// <summary>
    /// Starts a coroutine from a static context using the <see cref="CoroutineRunner"/> attached to <see cref="GameInstance.Instance"/>.
    /// If <see cref="GameInstance.Instance"/> is null, invokes <paramref name="onComplete"/> with <c>true</c> (aborted) and returns an inert handle.
    /// </summary>
    /// <param name="routine">The coroutine to execute.</param>
    /// <param name="onComplete">Optional callback invoked on completion. Receives <c>true</c> if aborted, <c>false</c> if finished normally.</param>
    /// <returns>A <see cref="Handle"/> that can be used to abort the coroutine.</returns>
    public static Handle RunStatic(IEnumerator routine, Action<bool> onComplete = null)
    {
        if (GameInstance.Instance != null)
            return GameInstance.Instance.ComponentsContainer.GetComponent<CoroutineRunner>().Run(routine, onComplete);

        Debug.LogWarning("[CoroutineRunner] GameInstance.Instance is null.");
        onComplete?.Invoke(true); // aborted
        return new Handle(null);
    }
}