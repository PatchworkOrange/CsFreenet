// Interfaces that hand-ported code declares for things fred passes a Node (or another
// converted class) to; the members already exist on the translated classes.
using Freenet.Client.Async;
using Freenet.Client.Filter;
using Freenet.Compat;
using Freenet.Keys;
using Freenet.Support.Api;

namespace Freenet.Node
{
    public partial class Node : Freenet.IO.Comm.IUdpSocketHandlerContext { }
}

namespace Freenet.Client.Async
{
    /// <summary>Inert until the client-layer persister is converted: persistence is disabled.</summary>
    public partial class ClientLayerPersister : IPersistentJobRunner
    {
        void IPersistentJobRunner.Queue(IPersistentJob persistentJob, int threadPriority) => throw new PersistenceDisabledException();

        void IPersistentJobRunner.QueueNormalOrDrop(IPersistentJob persistentJob) { }

        void IPersistentJobRunner.QueueInternal(IPersistentJob job, int threadPriority) => throw new PersistenceDisabledException();

        void IPersistentJobRunner.QueueInternal(IPersistentJob job) => throw new PersistenceDisabledException();

        void IPersistentJobRunner.SetCheckpointASAP() { }

        bool IPersistentJobRunner.HasLoaded() => false;

        ICheckpointLock IPersistentJobRunner.Lock() => throw new PersistenceDisabledException();

        bool IPersistentJobRunner.NewSalt() => false;

        bool IPersistentJobRunner.ShuttingDown() => false;
    }
}
