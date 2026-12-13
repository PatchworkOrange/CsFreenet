using Freenet.Client.Async;
using Freenet.Keys;

namespace Freenet.Node;

/// <summary>The request scheduler (port of freenet.node.RequestScheduler).</summary>
public interface IRequestScheduler
{
    /// <summary>Tell the scheduler that a request from a specific RequestGetter succeeded.</summary>
    void Succeeded(BaseSendableGet get, bool persistent);

    /// <summary>Cooldown period: 30 minutes.</summary>
    public const long COOLDOWN_PERIOD = 30 * 60 * 1000L;

    /// <summary>
    /// Number of retries before going into cooldown. This is a network-wide constant (ULPRs
    /// assume it); changing it would make this node misbehave relative to fred.
    /// </summary>
    public const int COOLDOWN_RETRIES = 3;

    long CountQueuedRequests();

    IKeysFetchingLocally FetchingKeys();

    void RemoveFetchingKey(Key key);

    void CallFailure(SendableGet get, LowLevelGetException e, int prio, bool persistent);

    void CallFailure(SendableInsert insert, LowLevelPutException exception, int prio, bool persistent);

    ClientContext GetContext();

    bool AddToFetching(Key key);

    ChosenBlock? GrabRequest();

    void RemoveRunningRequest(SendableRequest request);

    /// <summary>Is this request queued or running? Persistent requests only.</summary>
    bool IsRunningOrQueuedPersistentRequest(SendableRequest request);

    bool HasFetchingKey(Key key, BaseSendableGet? getterWaiting, bool persistent);

    bool AddRunningInsert(SendableInsert insert, ISendableRequestItemKey token);

    void RemoveRunningInsert(SendableInsert insert, ISendableRequestItemKey token);

    void WakeStarter();

    /// <summary>Do we want the key? (For offered keys / ULPRs.)</summary>
    bool WantKey(Key key);

    ClientRequestSelector GetSelector();
}
