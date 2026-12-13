using Freenet.Client;
using Freenet.Client.Async;
using Freenet.Keys;
using Freenet.Support;
using Freenet.Support.IO;
using static Freenet.Client.FetchException;

namespace Freenet.Node;

/// <summary>Keys and inserts currently being fetched/sent locally (port of freenet.node.KeysFetchingLocally).</summary>
public interface IKeysFetchingLocally
{
    /// <summary>Returns the time until which the key has recently failed, or 0.</summary>
    long CheckRecentlyFailed(Key key, bool realTime);

    /// <summary>Is this key currently being fetched locally? getterWaiting is told when the fetch finishes.</summary>
    bool HasKey(Key key, BaseSendableGet? getterWaiting);

    /// <summary>Is this insert currently running?</summary>
    bool HasInsert(ISendableRequestItemKey token);
}

/// <summary>A single block (or similar unit) within a SendableRequest.</summary>
public interface ISendableRequestItem
{
    /// <summary>Called when the item is no longer needed.</summary>
    void Dump();

    ISendableRequestItemKey GetKey();
}

/// <summary>Identifies a SendableRequestItem. Implementations must override Equals and GetHashCode.</summary>
public interface ISendableRequestItemKey
{
}

/// <summary>Groups requests for fair scheduling, e.g. by FCP client (port of freenet.node.RequestClient).</summary>
public interface IRequestClient
{
    /// <summary>Is this related to a persistent request?</summary>
    bool Persistent();

    /// <summary>Send the request with the real time flag enabled?</summary>
    bool RealTimeFlag();
}

/// <summary>Builds simple RequestClients (port of freenet.node.RequestClientBuilder).</summary>
public class RequestClientBuilder
{
    private bool persistent;
    private bool realTime;

    public RequestClientBuilder Persistent()
    {
        persistent = true;
        return this;
    }

    public RequestClientBuilder Persistent(bool persistent)
    {
        this.persistent = persistent;
        return this;
    }

    public RequestClientBuilder RealTime()
    {
        realTime = true;
        return this;
    }

    public RequestClientBuilder RealTime(bool realTime)
    {
        this.realTime = realTime;
        return this;
    }

    public IRequestClient Build() => new SimpleRequestClient(persistent, realTime);

    private sealed class SimpleRequestClient(bool persistent, bool realTime) : IRequestClient
    {
        public bool Persistent() => persistent;

        public bool RealTimeFlag() => realTime;
    }
}

/// <summary>Actually sends a chosen block (port of freenet.node.SendableRequestSender).</summary>
public interface ISendableRequestSender
{
    /// <summary>ONLY called by RequestStarter. Start the actual request using the NodeClientCore provided.</summary>
    /// <returns>True if a request was sent, false otherwise (in which case the request will be removed if it hasn't already been).</returns>
    bool Send(NodeClientCore node, IRequestScheduler sched, ClientContext context, ChosenBlock request);

    /// <summary>If true, the send call will block until the request completes.</summary>
    bool SendIsBlocking();
}

/// <summary>A low-level fetch failed (port of freenet.node.LowLevelGetException).</summary>
public class LowLevelGetException : LightweightException
{
    /// <summary>Decode failed, probably was bogus at source.</summary>
    public const int DECODE_FAILED = 1;
    /// <summary>Data was not in store and request was local-only.</summary>
    public const int DATA_NOT_FOUND_IN_STORE = 2;
    public const int INTERNAL_ERROR = 3;
    public const int DATA_NOT_FOUND = 4;
    public const int ROUTE_NOT_FOUND = 5;
    public const int REJECTED_OVERLOAD = 6;
    public const int TRANSFER_FAILED = 7;
    public const int VERIFY_FAILED = 8;
    public const int CANCELLED = 9;
    public const int RECENTLY_FAILED = 10;

    public static string GetMessage(int reason) => reason switch
    {
        DECODE_FAILED => "Decode of data failed, probably was bogus at source",
        DATA_NOT_FOUND_IN_STORE => "Data was not in store and request was local-only",
        INTERNAL_ERROR => "Internal error - probably a bug",
        DATA_NOT_FOUND => "Could not find the data",
        ROUTE_NOT_FOUND => "Could not find enough nodes to be sure that the data is not out there somewhere",
        REJECTED_OVERLOAD => "A node downstream either timed out or was overloaded (retry)",
        TRANSFER_FAILED => "Started to transfer data, then failed (should be rare)",
        VERIFY_FAILED => "Node sent us invalid data",
        CANCELLED => "Request cancelled",
        RECENTLY_FAILED => "Request killed by failure table due to recently DNFing on a downstream node",
        _ => "Unknown error code: " + reason,
    };

    public readonly int code;

    public LowLevelGetException(int code, string? message, Exception? t) : base(message, t) => this.code = code;

    public LowLevelGetException(int code, string message) : base(message) => this.code = code;

    public LowLevelGetException(int reason) : base(GetMessage(reason)) => code = reason;

    public LowLevelGetException(int reason, Exception t) : base(GetMessage(reason), t) => code = reason;

    public override string ToString() => base.ToString() + ':' + GetMessage(code);
}

/// <summary>
/// A request which can be sent by the request scheduler: a fetch for one or more keys, or an
/// insert of one or more blocks (port of freenet.node.SendableRequest).
/// </summary>
public abstract class SendableRequest : IRandomGrabArrayItem
{
    private readonly int hashCode;
    protected readonly bool realTimeFlag;
    protected RandomGrabArray? parentGrabArray;
    protected readonly bool persistent;

    private protected SendableRequest(bool persistent, bool realTimeFlag)
    {
        this.persistent = persistent;
        this.realTimeFlag = realTimeFlag;
        int oid = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);
        if (oid == 0) oid = 1;
        hashCode = oid;
    }

    public sealed override int GetHashCode() => hashCode;

    /// <summary>Get the priority class of the request.</summary>
    public abstract short GetPriorityClass();

    /// <summary>Choose a key to fetch. Must not modify any persisted structures.</summary>
    public abstract ISendableRequestItem? ChooseKey(IKeysFetchingLocally keys, ClientContext context);

    /// <summary>All key identifiers. Including those not currently eligible to be sent because they are on a cooldown queue, requests for them are in progress, etc.</summary>
    public abstract long CountAllKeys(ClientContext context);

    /// <summary>All key identifiers currently eligible to be sent. Does not include those currently running, on the cooldown queue etc.</summary>
    public abstract long CountSendableKeys(ClientContext context);

    /// <summary>Get or create a SendableRequestSender for this object.</summary>
    public abstract ISendableRequestSender GetSender(ClientContext context);

    /// <summary>If true, the request has been cancelled, or has completed, either way it need not be registered any more.</summary>
    public abstract bool IsCancelled();

    /// <summary>Get client context object. This isn't called as frequently as you might expect - once on registration, and then when there is an error.</summary>
    public abstract IRequestClient GetClient();

    /// <summary>Is this request persistent? MUST NOT CHANGE.</summary>
    public bool Persistent() => persistent;

    /// <summary>Get the ClientRequest.</summary>
    public abstract ClientRequester GetClientRequest();

    public virtual RandomGrabArray? GetParentGrabArray()
    {
        lock (this) return parentGrabArray;
    }

    IRequestSelectionTreeNode? IRequestSelectionTreeNode.GetParentGrabArray() => GetParentGrabArray();

    private RandomGrabArray? GrabParentGrabArray()
    {
        lock (this)
        {
            RandomGrabArray? ret = parentGrabArray;
            parentGrabArray = null;
            return ret;
        }
    }

    public bool KnowsParentGrabArray() => true;

    public void SetParentGrabArray(RandomGrabArray? parent)
    {
        lock (this) parentGrabArray = parent;
    }

    public abstract long GetWakeupTime(ClientContext context, long now);

    /// <summary>Unregister the request.</summary>
    /// <param name="oldPrio">If we are changing priorities it can matter what the old priority is. -1 otherwise.</param>
    public virtual void Unregister(ClientContext context, short oldPrio)
    {
        RandomGrabArray? arr = GrabParentGrabArray();
        if (arr != null)
        {
            lock (GetScheduler(context)) arr.Remove(this, context);
        }
        else if (Logger.ShouldLog(LogLevel.MINOR, this))
            Logger.Minor(this, "Cannot unregister " + this + " : not registered", new Exception("debug"));
    }

    public abstract ClientRequestScheduler GetScheduler(ClientContext context);

    /// <summary>Is this an SSK? For purposes of determining which scheduler to use.</summary>
    public abstract bool IsSSK();

    /// <summary>Is this an insert? For purposes of determining which scheduler to use.</summary>
    public abstract bool IsInsert();

    /// <summary>Requeue after an internal error.</summary>
    public abstract void InternalError(Exception t, IRequestScheduler sched, ClientContext context, bool persistent);

    public bool RealTimeFlag() => realTimeFlag;

    /// <summary>The object's default ToString (for subclasses that override ToString).</summary>
    protected string ObjectToString() => GetType().FullName + "@" + hashCode.ToString("x");

    public virtual bool ReduceWakeupTime(long wakeupTime, ClientContext context)
    {
        RandomGrabArray? parent = GetParentGrabArray();
        if (parent == null) return false;
        return parent.ReduceWakeupTime(wakeupTime, context);
    }

    public virtual void ClearWakeupTime(ClientContext context)
    {
        RandomGrabArray? parent = GetParentGrabArray();
        parent?.ClearWakeupTime(context);
    }

    public virtual IClientRequestSchedulerGroup GetSchedulerGroup() => GetClientRequest().GetSchedulerGroup();
}

/// <summary>A SendableRequest that fetches keys (port of freenet.node.BaseSendableGet).</summary>
public abstract class BaseSendableGet : SendableRequest
{
    protected BaseSendableGet(bool persistent, bool realTimeFlag) : base(persistent, realTimeFlag) { }

    /// <summary>Get a numbered key to fetch.</summary>
    public abstract Key? GetNodeKey(ISendableRequestItem token);

    /// <summary>Called after checking the datastore and before registering the request to be sent.</summary>
    /// <returns>True if the request is finished (it found everything it wanted in the store).</returns>
    public abstract bool PreRegister(ClientContext context, bool toNetwork);
}

/// <summary>A low-level key fetch which can be sent immediately (port of freenet.node.SendableGet).</summary>
public abstract class SendableGet : BaseSendableGet
{
    /// <summary>Parent BaseClientGetter. Required for schedulers.</summary>
    public readonly ClientRequester parent;

    /// <summary>Get a numbered key to fetch.</summary>
    public abstract ClientKey? GetKey(ISendableRequestItem token);

    public override Key? GetNodeKey(ISendableRequestItem token) => GetKey(token)?.GetNodeKey(true);

    /// <summary>What keys are we interested in? For purposes of checking the datastore.</summary>
    public abstract Key[] ListKeys();

    /// <summary>Get the fetch context (settings) object.</summary>
    public abstract FetchContext GetContext();

    /// <summary>Called when/if the low-level request fails.</summary>
    public abstract void OnFailure(LowLevelGetException e, ISendableRequestItem token, ClientContext context);

    protected SendableGet(ClientRequester parent, bool realTimeFlag) : base(parent.Persistent(), realTimeFlag) => this.parent = parent;

    internal static readonly ISendableRequestSender sender = new SendableGetRequestSender();

    public override ISendableRequestSender GetSender(ClientContext context) => sender;

    public override ClientRequestScheduler GetScheduler(ClientContext context) =>
        IsSSK() ? context.GetSskFetchScheduler(realTimeFlag) : context.GetChkFetchScheduler(realTimeFlag);

    /// <summary>Get the time at which the key specified by the given token will wake up from the cooldown queue.</summary>
    public abstract long GetCooldownWakeup(ISendableRequestItem token, ClientContext context);

    public override void InternalError(Exception t, IRequestScheduler sched, ClientContext context, bool persistent)
    {
        Logger.Error(this, "Internal error on " + this + " : " + t, t);
        sched.CallFailure(this, new LowLevelGetException(LowLevelGetException.INTERNAL_ERROR, t.Message, t), NativeThread.MAX_PRIORITY, persistent);
    }

    public sealed override bool IsInsert() => false;

    public override void Unregister(ClientContext context, short oldPrio)
    {
        base.Unregister(context, oldPrio);
        context.checker?.RemoveRequest(this, persistent, context, oldPrio == -1 ? GetPriorityClass() : oldPrio);
    }

    public static FetchException TranslateException(LowLevelGetException e)
    {
        switch (e.code)
        {
            case LowLevelGetException.DATA_NOT_FOUND:
            case LowLevelGetException.DATA_NOT_FOUND_IN_STORE:
                return new FetchException(FetchExceptionMode.DATA_NOT_FOUND);
            case LowLevelGetException.RECENTLY_FAILED:
                return new FetchException(FetchExceptionMode.RECENTLY_FAILED);
            case LowLevelGetException.DECODE_FAILED:
                return new FetchException(FetchExceptionMode.BLOCK_DECODE_ERROR);
            case LowLevelGetException.INTERNAL_ERROR:
                return new FetchException(FetchExceptionMode.INTERNAL_ERROR);
            case LowLevelGetException.REJECTED_OVERLOAD:
                return new FetchException(FetchExceptionMode.REJECTED_OVERLOAD);
            case LowLevelGetException.ROUTE_NOT_FOUND:
                return new FetchException(FetchExceptionMode.ROUTE_NOT_FOUND);
            case LowLevelGetException.TRANSFER_FAILED:
                return new FetchException(FetchExceptionMode.TRANSFER_FAILED);
            case LowLevelGetException.VERIFY_FAILED:
                return new FetchException(FetchExceptionMode.BLOCK_DECODE_ERROR);
            case LowLevelGetException.CANCELLED:
                return new FetchException(FetchExceptionMode.CANCELLED);
            default:
                Logger.Error(typeof(SendableGet), "Unknown LowLevelGetException code: " + e.code);
                return new FetchException(FetchExceptionMode.INTERNAL_ERROR, "Unknown error code: " + e.code);
        }
    }

    public override bool ReduceWakeupTime(long wakeupTime, ClientContext context)
    {
        bool ret = base.ReduceWakeupTime(wakeupTime, context);
        if (parent is IWantsCooldownCallback cb)
            context.GetJobRunner(persistent).QueueNormalOrDrop(new PersistentJob(ctx =>
            {
                cb.EnterCooldown(GetClientGetState(), wakeupTime, ctx);
                return false;
            }));
        return ret;
    }

    public override void ClearWakeupTime(ClientContext context)
    {
        base.ClearWakeupTime(context);
        if (parent is IWantsCooldownCallback cb)
            context.GetJobRunner(persistent).QueueNormalOrDrop(new PersistentJob(_ =>
            {
                cb.ClearCooldown(GetClientGetState());
                return false;
            }));
    }

    protected abstract IClientGetState GetClientGetState();
}

/// <summary>Callback interface for a low level insert (port of freenet.node.SendableInsert).</summary>
public abstract class SendableInsert : SendableRequest
{
    protected SendableInsert(bool persistent, bool realTimeFlag) : base(persistent, realTimeFlag) { }

    /// <summary>Called when we successfully insert the data.</summary>
    public abstract void OnSuccess(ISendableRequestItem keyNum, ClientKey key, ClientContext context);

    /// <summary>Called when we don't!</summary>
    public abstract void OnFailure(LowLevelPutException e, ISendableRequestItem keyNum, ClientContext context);

    public override void InternalError(Exception t, IRequestScheduler sched, ClientContext context, bool persistent)
    {
        Logger.Error(this, "Internal error on " + this + " : " + t, t);
        sched.CallFailure(this, new LowLevelPutException(LowLevelPutException.INTERNAL_ERROR, t.Message, t), NativeThread.MAX_PRIORITY, persistent);
    }

    public sealed override bool IsInsert() => true;

    public override ClientRequestScheduler GetScheduler(ClientContext context) =>
        IsSSK() ? context.GetSskInsertScheduler(realTimeFlag) : context.GetChkInsertScheduler(realTimeFlag);

    public abstract bool CanWriteClientCache();

    public abstract bool LocalRequestOnly();

    public abstract bool ForkOnCacheable();

    /// <summary>Encoded a key.</summary>
    public abstract void OnEncode(ISendableRequestItem token, ClientKey key, ClientContext context);

    public abstract bool IsEmpty();

    public override long GetWakeupTime(ClientContext context, long now) => IsEmpty() ? -1 : 0;

    private bool resumed;

    /// <exception cref="InsertException"/>
    /// <exception cref="ResumeFailedException"/>
    public void OnResume(ClientContext context)
    {
        lock (this)
        {
            if (resumed) return;
            resumed = true;
        }
        InnerOnResume(context);
    }

    protected abstract void InnerOnResume(ClientContext context);
}
