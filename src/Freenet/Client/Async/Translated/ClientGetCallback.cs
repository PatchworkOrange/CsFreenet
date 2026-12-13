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

namespace Freenet.Client.Async;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/** Internal callback interface for requests. Methods are called on the database thread if the request
 * is persistent, otherwise on whatever thread completed the request (therefore with a null container).
 */
public interface IClientGetCallback : IClientBaseCallback {
	/** Called on successful fetch. Caller should schedule a job on the Ticker
	 * or Executor (on the ClientContext) if it needs to do much work. */
	public void OnSuccess(FetchResult result, ClientGetter state);

	/** Called on failed/canceled fetch. Caller should schedule a job on the Ticker
	 * or Executor (on the ClientContext) if it needs to do much work. */
	public void OnFailure(FetchException e, ClientGetter state);
}
