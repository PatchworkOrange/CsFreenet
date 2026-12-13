using Freenet.Keys;
using Freenet.Node;
using Freenet.Client;
using Freenet.Client.Events;
using Freenet.Client.Filter;
using Freenet.Support.Api;
using Freenet.Support.Compress;
using Freenet.Store;
using Freenet.Crypt;
using Freenet.Client.Async;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Node;

public class NullSendableRequestItem : ISendableRequestItem, ISendableRequestItemKey {

	public static readonly NullSendableRequestItem nullItem = new NullSendableRequestItem();

	public virtual void Dump() {
		// Do nothing, we will be GC'ed.
	}

	public virtual ISendableRequestItemKey GetKey() {
		return this;
	}

}
