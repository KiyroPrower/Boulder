namespace Boulder.Sdk.Events;

public interface IEventBus
{
    void Subscribe<TEvent>(string ownerId, Action<TEvent> handler, EventPriority priority = EventPriority.Normal)
        where TEvent : BoulderEvent;

    int UnsubscribeOwner(string ownerId);

    void Publish<TEvent>(TEvent evt) where TEvent : BoulderEvent;
}
