using UnityEngine;

#if MIRROR
using Mirror;
#elif NETCODE
using Unity.Netcode;
#endif

namespace UnityGameFrameworkImplementations.Core
{
#if MIRROR
    /// <summary>
    /// Base class to link network types with NetworkBehaviour when using Mirror.
    /// Useful so base abstract classes like AbstractActor can inherit from it
    /// without knowing the networking solution.
    /// </summary>
    public abstract class NetBehaviour : NetworkBehaviour
    {
        /// <summary>
        /// Despawns the networked object on the server if spawned, otherwise destroys the GameObject locally.
        /// </summary>
        public void DespawnOrDestroy()
        {
            if (netIdentity != null && isServer)
            {
                NetworkServer.Destroy(gameObject);
            }
            else
            {
                Destroy(gameObject);
            }
        }
    }

#elif NETCODE
    /// <summary>
    /// Base class to link network types with NetworkBehaviour when using Netcode for GameObjects.
    /// Useful so base abstract classes like AbstractActor can inherit from it
    /// without knowing the networking solution.
    /// </summary>
    public abstract class NetBehaviour : NetworkBehaviour
    {
        /// <summary>
        /// Despawns the <see cref="NetworkObject"/> (destroying it) if spawned, otherwise destroys the GameObject locally.
        /// </summary>
        public void DespawnOrDestroy()
        {
            if (NetworkObject != null && NetworkObject.IsSpawned)
            {
                NetworkObject.Despawn(true);
            }
            else
            {
                Destroy(gameObject);
            }
        }
    }
#else
    /// <summary>
    /// Base class to link network types with MonoBehaviour when no networking solution is used.
    /// Useful so base abstract classes like AbstractActor can inherit from it
    /// without knowing the networking solution.
    /// </summary>
    public abstract class NetBehaviour : MonoBehaviour
    {
        /// <summary>
        /// Destroys the GameObject locally.
        /// </summary>
        public void DespawnOrDestroy()
        {
            Destroy(gameObject);
        }
    }
#endif
}