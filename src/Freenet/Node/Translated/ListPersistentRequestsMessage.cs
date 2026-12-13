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
public partial class ListPersistentRequestsMessage : FCPMessage {

	internal const string NAME = "ListPersistentRequests";
	private readonly string identifier;

	public ListPersistentRequestsMessage(SimpleFieldSet fs) {
		identifier = fs.JGet("Identifier");
	}
	
	public override SimpleFieldSet GetFieldSet() {
		return new SimpleFieldSet(true);
	}
	
	public override string GetName() {
		return NAME;
	}
	
	public abstract partial class ListJob : IPersistentJob {

		internal PersistentRequestClient client;
		internal FCPConnectionOutputHandler outputHandler;
		protected internal readonly string listRequestIdentifier;
		internal bool sentRestartJobs;

		internal ListJob(PersistentRequestClient client, FCPConnectionOutputHandler outputHandler, string listRequestIdentifier) {
			this.client = client;
			this.outputHandler = outputHandler;
			this.listRequestIdentifier = listRequestIdentifier;
		}
		
		internal int progressCompleted = 0;
		internal int progressRunning = 0;
		
		public virtual bool Run(ClientContext context) {
			while(!sentRestartJobs) {
				if(outputHandler.IsQueueHalfFull()) {
					Reschedule(context);
					return false;
				}
				int p = client.QueuePendingMessagesOnConnectionRestart(outputHandler, listRequestIdentifier, progressCompleted, 30);
				if(p <= progressCompleted) {
					sentRestartJobs = true;
					break;
				}
				progressCompleted = p;
			}
			if(NoRunning()) {
				Complete(context);
			}
			while(true) {
				if(outputHandler.IsQueueHalfFull()) {
					Reschedule(context);
					return false;
				}
				int p = client.QueuePendingMessagesFromRunningRequests(outputHandler, listRequestIdentifier, progressRunning, 30);
				if(p <= progressRunning) {
					Complete(context);
					return false;
				}
				progressRunning = p;
			}
		}
		
		internal abstract void Reschedule(ClientContext context);
		
		internal abstract void Complete(ClientContext context);
		
		protected internal virtual bool NoRunning() {
			return false;
		}
		
	}

	public abstract partial class TransientListJob : ListJob, IRunnable {

		internal ClientContext context;

		internal TransientListJob(PersistentRequestClient client, FCPConnectionOutputHandler handler, ClientContext context, string listRequestIdentifier) : base(client, handler, listRequestIdentifier) {
			this.context = context;
		}
		
		public virtual void Run() {
			Run(context);
		}

		internal override void Reschedule(ClientContext context) {
			context.ticker.QueueTimedJob(this, 100);
		}
		
	}
	
	public abstract partial class PersistentListJob : ListJob, IPersistentJob, IRunnable {
		
		internal ClientContext context;

		internal PersistentListJob(PersistentRequestClient client, FCPConnectionOutputHandler handler, ClientContext context, string listRequestIdentifier) : base(client, handler, listRequestIdentifier) {
			this.context = context;
		}
		
		internal override void Reschedule(ClientContext context) {
			context.ticker.QueueTimedJob(this, 100);
		}
		
		public virtual void Run() {
		    try {
		        context.jobRunner.Queue(this, NativeThread.HIGH_PRIORITY-1);
		    } catch (PersistenceDisabledException e) {
		        outputHandler.Queue(new EndListPersistentRequestsMessage(listRequestIdentifier));
		    }
		}
		
	}
	
	public override void Run(FCPConnectionHandler handler, Freenet.Node.Node node)
			{
		
		PersistentRequestClient rebootClient = handler.GetRebootClient();

		TransientListJob job = new TransientListJob_Anon2(this, handler, node, rebootClient);
		job.Run();
	}


	public partial class TransientListJob_Anon1 : TransientListJob {
	internal ListPersistentRequestsMessage outer;

		internal ClientContext context;
		internal PersistentRequestClient globalRebootClient;
		internal TransientListJob_Anon2 __enclosing;
		internal TransientListJob_Anon1(ListPersistentRequestsMessage outer, ClientContext context, PersistentRequestClient globalRebootClient, TransientListJob_Anon2 __enclosing) : base(globalRebootClient, __enclosing.outputHandler, context, __enclosing.listRequestIdentifier) { this.outer = outer; this.__enclosing = __enclosing; this.context = context; this.globalRebootClient = globalRebootClient; }


						internal override void Complete(ClientContext context) {
							__enclosing.FinishComplete(context);
						}
						
					
	}

	public partial class PersistentListJob_Anon1 : PersistentListJob {
	internal ListPersistentRequestsMessage outer;

		internal ClientContext context;
		internal PersistentRequestClient globalForeverClient;
		internal PersistentListJob_Anon2 __enclosing;
		internal PersistentListJob_Anon1(ListPersistentRequestsMessage outer, ClientContext context, PersistentRequestClient globalForeverClient, PersistentListJob_Anon2 __enclosing) : base(globalForeverClient, __enclosing.outputHandler, context, __enclosing.listRequestIdentifier) { this.outer = outer; this.__enclosing = __enclosing; this.context = context; this.globalForeverClient = globalForeverClient; }


                        						internal override void Complete(
                        								ClientContext context) {
                        							__enclosing.FinishFinal();
                        						}
                        						
                        					
	}

	public partial class PersistentListJob_Anon2 : PersistentListJob {
	internal ListPersistentRequestsMessage outer;

		internal ClientContext context;
		internal PersistentRequestClient foreverClient;
		internal FCPConnectionHandler handler;
		internal TransientListJob_Anon2 __enclosing;
		internal PersistentListJob_Anon2(ListPersistentRequestsMessage outer, ClientContext context, PersistentRequestClient foreverClient, FCPConnectionHandler handler, TransientListJob_Anon2 __enclosing) : base(foreverClient, __enclosing.outputHandler, context, __enclosing.listRequestIdentifier) { this.outer = outer; this.__enclosing = __enclosing; this.context = context; this.foreverClient = foreverClient; this.handler = handler; }


                        			internal override void Complete(ClientContext context) {
                        				if(handler.GetRebootClient().watchGlobal) {
                        					PersistentRequestClient globalForeverClient = handler.GetServer().GetGlobalForeverClient();
                        					PersistentListJob job = new PersistentListJob_Anon1(outer, context, globalForeverClient, this);
                        					job.Run(context);
                        				} else {
                        					FinishFinal();
                        				}
                        			}

                        			internal virtual void FinishFinal() {
                        				outputHandler.Queue(new EndListPersistentRequestsMessage(listRequestIdentifier));
                        			}
                        			
                        		
	}

	public partial class TransientListJob_Anon2 : TransientListJob {
	internal ListPersistentRequestsMessage outer;

		internal FCPConnectionHandler handler;
		internal Freenet.Node.Node node;
		internal PersistentRequestClient rebootClient;
		internal TransientListJob_Anon2(ListPersistentRequestsMessage outer, FCPConnectionHandler handler, Freenet.Node.Node node, PersistentRequestClient rebootClient) : base(rebootClient, handler.GetOutputHandler(), node.GetClientCore().GetClientContext(), outer.identifier) { this.outer = outer; this.handler = handler; this.node = node; this.rebootClient = rebootClient; }


			internal override void Complete(ClientContext context) {
				
				if(handler.GetRebootClient().watchGlobal) {
					PersistentRequestClient globalRebootClient = handler.GetServer().GetGlobalRebootClient();

					TransientListJob job = new TransientListJob_Anon1(outer, context, globalRebootClient, this);
					job.Run();
				} else {
					FinishComplete(context);
				}
				
			}

			internal virtual void FinishComplete(ClientContext context) {
					try {
                        context.jobRunner.Queue(new PersistentJob(context => {
                        		PersistentRequestClient foreverClient = handler.GetForeverClient();
                        		PersistentListJob job = new PersistentListJob_Anon2(outer, context, foreverClient, handler, this);
                        		job.Run(context);
                        		return false;
                        	}), NativeThread.HIGH_PRIORITY-1);
                    } catch (PersistenceDisabledException e) {
                        handler.Send(new EndListPersistentRequestsMessage(listRequestIdentifier));
                    }
			}
			
		
	}
}
