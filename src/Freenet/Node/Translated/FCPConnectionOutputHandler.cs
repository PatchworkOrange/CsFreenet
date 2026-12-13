using Freenet.Keys;
using Freenet.Node;
using Freenet.Client;
using Freenet.Client.Events;
using Freenet.Support.Api;
using Freenet.Support.IO;
using Freenet.Support.Mathematics;
using Freenet.Support.Transport.IP;
using Freenet.Store;
using Freenet.Crypt;
using Freenet.Client.Async;
using Freenet.IO;
using Freenet.IO.Comm;
using Freenet.IO.Xfer;
using Freenet.Config;
using Freenet.L10n;
using Freenet.Node.UserAlerts;
using Freenet.Node.Stats;
using Freenet.Node.Probe;
using Freenet.Client.Filter;
using Freenet.Store.Caching;
using Freenet.Pluginmanager;
using Freenet.Node.Diagnostics;
using Freenet.Node.Diagnostics.Threads;
using Freenet.Clients.Http;
using Freenet.Clients.Fcp;
using Freenet.Node.Updater;
using Freenet.Clients.Http.Bookmark;
using Freenet.Clients.Http.Wizardsteps;
using Freenet.Support.Compress;
using Freenet.Crypt.Ciphers;
using Freenet.Store.SaltedHash;
using Freenet.Clients.Http.Complexhtmlnodes;
using Freenet.Support.Transport.IP;
using Freenet.Store.Caching;
using Freenet.Clients.Http.Updateableelements;
using Freenet.Clients.Http.Ajaxpush;
using Freenet.Clients.Http.Geoip;
using Freenet.Clients.Http.Utils;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Fcp;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
public partial class FCPConnectionOutputHandler : IRunnable {

	internal FCPConnectionHandler handler;
	internal JavaLinkedList<FCPMessage> outQueue;
	// Synced on outQueue
	private bool closedOutputQueue;

        private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(FCPConnectionOutputHandler));
        private static bool logDEBUG => Logger.ShouldLog(LogLevel.DEBUG, typeof(FCPConnectionOutputHandler));
	private static readonly bool __staticInit1 = StaticInit1();
	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;
	}
	
	public FCPConnectionOutputHandler(FCPConnectionHandler handler) {
		this.handler = handler;
		this.outQueue = new JavaLinkedList<FCPMessage>();
	}

	internal virtual void Start() {
		if (handler.GetSocket() == null)
			return;
		handler.GetServer().GetNode().GetExecutor().Execute(this, "FCP output handler for "+handler.GetSocket().GetRemoteSocketAddress()+ ':' +handler.GetSocket().GetPort());
	}
	
	public virtual void Run() {
		try {
			RealRun();
		} catch (IOException e) {
			if(logMINOR)
				Logger.Minor(this, "Caught "+e, e);
		} catch (Exception t) {
			Logger.Error(this, "Caught "+t, t);
		} finally {
			// Set the closed flag so that onClosed(), both on this thread and the input thread, doesn't wait forever.
			// This happens in realRun() on a healthy exit, but we must do it here too to handle an exceptional exit.
			// I.e. the other side closed the connection, and we threw an IOException.
			lock (outQueue) {
				closedOutputQueue = true;
			}
		}
		handler.Close();
		handler.ClosedOutput();
	}
 
	private void RealRun() {
		Stream os = new BufferedStream(handler.GetSocket().GetOutputStream(), 4096);
		while(true) {
			bool closed;
			FCPMessage msg = null;
			bool flushed = false;
			while(true) {
				closed = handler.IsClosed();
				bool shouldFlush = false;
				lock (outQueue) {
					if(outQueue.JIsEmpty()) {
						if(closed) {
							closedOutputQueue = true;
							Monitor.PulseAll(outQueue);
							break;
						}
						if(!flushed)
							shouldFlush = true;
						else {
							try {
								Monitor.Wait(outQueue, (int)Math.Min(int.MaxValue, 1000));
							} catch (ThreadInterruptedException e) {
								// Ignore
							}
							continue;
						}
					} else {
						msg = outQueue.RemoveFirst();
					}
				}
				if(shouldFlush) {
					if(logMINOR) Logger.Minor(this, "Flushing");
					os.Flush();
					flushed = true;
					continue;
				} else {
					break;
				}
			}
			if(msg == null) {
				if(closed) {
					os.Flush();
					os.Close();
					return;
				}
			} else {
				if(logMINOR) Logger.Minor(this, "Sending "+msg);
				msg.Send(os);
				flushed = false;
			}
		}
	}

    /**
     * @deprecated
     *     Use {@link FCPConnectionHandler#send(FCPMessage)} instead of using public access to the
     *     member variable {@link FCPConnectionHandler#getOutputHandler()} to call this function here
     *     upon the outputHandler. In other words: Replace
     *     <code>fcpConnectionHandler.outputHandler.queue(...)</code>
     *     with <code>fcpConnectionHandler.send(...)</code><br>
     *     TODO: The deprecation is merely to enforce people to stop using the said member variable
     *     in a public way. The function itself is fine to stay. Once the public usage has been
     *     replaced by the suggested way of using send(), please make the member variable
     *     {@link FCPConnectionHandler#getOutputHandler()} private and remove the deprecation at this
     *     function here.
     */
    public virtual void Queue(FCPMessage msg) {
		if(logDEBUG)
			Logger.Debug(this, "Queueing "+msg, new Exception("debug"));
		if(msg == null) throw new NullReferenceException();
		bool neverDropAMessage = handler.GetServer().NeverDropAMessage();
		int MAX_QUEUE_LENGTH = handler.GetServer().MaxMessageQueueLength();
		lock (outQueue) {
			if(closedOutputQueue) {
				Logger.Error(this, "Closed already: "+this+" queueing message "+msg);
				// FIXME throw something???
				return;
			}
			if(outQueue.Size() >= MAX_QUEUE_LENGTH) {
				if(neverDropAMessage) {
					Logger.Error(this, "FCP message queue length is "+outQueue.Size()+" for "+handler+" - not dropping message as configured...");
				} else {
					Logger.Error(this, "Dropping FCP message to "+handler+" : "+outQueue.Size()+" messages queued - maybe client died?", new Exception("debug"));
					return;
				}
			}
			outQueue.JAdd(msg);
			Monitor.PulseAll(outQueue);
		}
	}

	public virtual void OnClosed() {
		lock (outQueue) {
			Monitor.PulseAll(outQueue);
			// Give a chance to the output handler to flush
			// its queue before the socket is closed
			// @see #2019 - nextgens
			while(!outQueue.JIsEmpty()) {
				if(closedOutputQueue) return;
				try {
					Monitor.Wait(outQueue, (int)Math.Min(int.MaxValue, 1500));
				} catch (ThreadInterruptedException e) {
					continue;
				}
			}
		}
	}

	public virtual bool IsQueueHalfFull() {
		int MAX_QUEUE_LENGTH = handler.GetServer().MaxMessageQueueLength();
		lock (outQueue) {
			return outQueue.Size() > MAX_QUEUE_LENGTH / 2;
		}
	}
	

	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}
}
