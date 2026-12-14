#nullable enable

using System.Collections.Generic;
using UnityEngine;
using GameFramework;
using GameFramework.Bus;
using GameFramework.Dependencies;
using UnityGameFrameworkImplementations.Optimisation;
using UnityGameFrameworkImplementations.Communications;
using UnityGameFrameworkImplementations.Inventory;

namespace UnityGameFrameworkImplementations.Core
{
    /// <summary>
    /// Concrete implementation of the global GameInstance.
    /// Manages the lifecycle of global services, the system-wide event bus, and the active GameMode.
    /// Persists across scene loads via DontDestroyOnLoad.
    /// </summary>
    [DefaultExecutionOrder(-9999)] // Ensure this initializes before almost everything else
    public class GameInstance : MonoEntity, IGameInstance
    {
        /// <summary>
        /// Singleton accessor.
        /// This should be the only singleton in the entire game!
        /// Use IComponentsContainer to register other global services in a more testable way.
        /// </summary>
        public static IGameInstance? Instance { get; private set; }

        #region IGameInstance Implementation
        public IGameMode? CurrentGameMode { get; set; }

        #endregion


        protected override void Awake()
        {
            ManageSingleton();
            
            if (ReferenceEquals(Instance, this))
            {
                ComponentsContainerField.RegisterComponents(GetServices());
            }
            
            base.Awake();
        }


        private void OnDestroy()
        {
            if (ReferenceEquals(Instance, this))
            {
                CurrentGameMode = null;
                Instance = null;
            }
        }

        /// <summary>
        /// Handles the DontDestroyOnLoad singleton logic.
        /// </summary>
        private void Update()
        {
            DeferredEventBus.TickAll(Time.deltaTime);
        }

        private void ManageSingleton()
        {
            if (Instance != null && Instance != this)
            {
                Debug.LogWarning($"[GameInstance] Duplicate GameInstance detected on {gameObject.name}. Destroying duplicate.");
                Destroy(gameObject);
                return;
            }

            Instance = this;
            transform.SetParent(null);
            DontDestroyOnLoad(gameObject);
        }


        /// <summary>
        /// At the start of the game, register all services to be used via dependency injection.
        /// All services returned by this method will be registered in the Services container.
        /// </summary>
        protected virtual IEnumerable<object> GetServices()
        {
            yield return new ResourcesItemRegistry();
            yield return gameObject.AddComponent<UpdateDistributor>();
            yield return gameObject.AddComponent<CoroutineRunner>();
        }
    }
}