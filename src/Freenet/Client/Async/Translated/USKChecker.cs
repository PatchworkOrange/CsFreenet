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
/**
 * Checks a single USK slot.
 * 
 * Not persistent, used by USKFetcher.
 */
public class USKChecker : BaseSingleFileFetcher {

	internal IUSKCheckerCallback cb;
	private int dnfs;
	
	private long cooldownWakeupTime;

        private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(USKChecker));


	internal USKChecker(IUSKCheckerCallback cb, ClientKey key, int maxRetries, FetchContext ctx, ClientRequester parent, bool realTimeFlag) : base(key, maxRetries, ctx, parent, false, realTimeFlag) {
		this.cb = cb;
        if(logMINOR)
            Logger.Minor(typeof(USKChecker), "Created USKChecker for "+key+" : "+this);
	}
	
	public override void OnSuccess(IClientKeyBlock block, bool fromStore, object token, ClientContext context) {
		// No need to check from here since USKFetcher will be told anyway.
		cb.OnSuccess((ClientSSKBlock)block, context);
	}

	public override void OnFailure(LowLevelGetException e, ISendableRequestItem token, ClientContext context) {
	    if(logMINOR)
	        Logger.Minor(this, "onFailure: "+e+" for "+this);
		// Firstly, can we retry?
		bool canRetry;
		switch(e.code) {
		case LowLevelGetException.CANCELLED:
		case LowLevelGetException.DECODE_FAILED:
			// Cannot retry
			canRetry = false;
			break;
		case LowLevelGetException.DATA_NOT_FOUND:
		case LowLevelGetException.DATA_NOT_FOUND_IN_STORE:
		case LowLevelGetException.RECENTLY_FAILED:
			dnfs++;
			canRetry = true;
			break;
		case LowLevelGetException.INTERNAL_ERROR:
		case LowLevelGetException.REJECTED_OVERLOAD:
		case LowLevelGetException.ROUTE_NOT_FOUND:
		case LowLevelGetException.TRANSFER_FAILED:
		case LowLevelGetException.VERIFY_FAILED:
			// Can retry
			canRetry = true;
			break;
		default:
			Logger.Error(this, "Unknown low-level fetch error code: "+e.code, new Exception("error"));
			canRetry = true;
		 break; }

		if(canRetry && Retry(context)) return;
		
		// Ran out of retries.
		UnregisterAll(context);
		if(e.code == LowLevelGetException.CANCELLED){
			cb.OnCancelled(context);
			return;
		}else if(e.code == LowLevelGetException.DECODE_FAILED){
			cb.OnFatalAuthorError(context);
			return;
		}
		// Rest are non-fatal. If have DNFs, DNF, else network error.
		if(dnfs > 0)
			cb.OnDNF(context);
		else
			cb.OnNetworkError(context);
	}

	public string ToString() {
		return "USKChecker for "+key.GetURI()+" for "+cb;
	}

	public override short GetPriorityClass() {
		return cb.GetPriority();
	}
	
	protected internal override void OnEnterFiniteCooldown(ClientContext context) {
		cb.OnEnterFiniteCooldown(context);
	}

	protected internal override void NotFoundInStore(ClientContext context) {
		// Ran out of retries.
		UnregisterAll(context);
		// Rest are non-fatal. If have DNFs, DNF, else network error.
		cb.OnDNF(context);
	}

	protected internal override void OnBlockDecodeError(ISendableRequestItem token, ClientContext context) {
		OnFailure(new LowLevelGetException(LowLevelGetException.DECODE_FAILED), token, context);
	}

    protected override IClientGetState GetClientGetState() {
        return null;
    }

}
