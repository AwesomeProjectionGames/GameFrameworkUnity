using GameFramework.Dependencies;

namespace GameFramework.Spectating
{
    /// <summary>
    /// A GameObjectUnityEventsSpectated registered as an IEntityComponent on actors.
    /// Spectating lifecycle is driven by the possessing controller (e.g. NetworkedController).
    /// </summary>
    public class ActorUnityEventsSpectated : GameObjectUnityEventsSpectated, IEntityComponent
    {
        public IEntity Entity { get; set; }
    }
}