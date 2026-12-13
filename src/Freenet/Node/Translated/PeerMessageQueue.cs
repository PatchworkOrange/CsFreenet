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

namespace Freenet.Node;

/**
 * Queue of messages to send to a node. Ordered first by priority then by time.
 * Will soon be round-robin between different transfers/UIDs/clients too.
 * @author Matthew Toseland <toad@amphibian.dyndns.org> (0xE43DA450)
 */
public partial class PeerMessageQueue {

	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(PeerMessageQueue));
	private static bool logDEBUG => Logger.ShouldLog(LogLevel.DEBUG, typeof(PeerMessageQueue));

	private static readonly bool __staticInit1 = StaticInit1();

	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;

	}

	private readonly PrioQueue[] queuesByPriority;
	
	public partial class PrioQueue {
		
		// FIXME refactor into PrioQueue and RoundRobinByUIDPrioQueue
		internal PrioQueue(long timeout, bool timeoutSinceLastSend) {
			this.timeout = timeout;
			this.roundRobinBetweenUIDs = timeoutSinceLastSend;
		}
		
		/** The timeout, period after which messages become urgent. */
		internal long timeout;
		/** If true, do round-robin between UID's, and count the timeout relative
		 * to the last send. Block transfers need this - both realtime and bulk. */
		internal bool roundRobinBetweenUIDs;
		
		public partial class Items : DoublyLinkedListItem {
			/** List of messages to send. Stuff to send first is at the beginning. */
			internal JavaLinkedList<MessageItem> items;
			internal long id;
			internal long timeLastSent;
			internal Items(long id, long initialTimeLastSent) {
				items = new JavaLinkedList<MessageItem>();
				this.id = id;
				timeLastSent = initialTimeLastSent;
			}
			public virtual void AddLast(MessageItem item) {
				items.AddLast(item);
			}
			public virtual void AddFirst(MessageItem item) {
				items.AddFirst(item);
			}
			public virtual bool Remove(MessageItem item) {
				return items.JRemove(item);
			}
			public override string ToString() {
				return base.ToString()+":"+id+":"+items.Size()+":"+timeLastSent;
			}
			public bool JRemove(MessageItem item) => Remove(item);
}
		
		/** Maximum inter-packet time is 2 minutes for a block transfer (when we have bulk
		 * flag this will be no higher, and it might be reduced to 30 seconds). Requests
		 * can wait for 2 minutes now, maybe 10 minutes in future, but round-robin is 
		 * intended for frequent messages - it doesn't matter in that case. So 3 minutes 
		 * is plenty. */
		internal static readonly long FORGET_AFTER = 3*60*1000;

		/** Using DoublyLinkedListImpl so that we can move stuff around without the 
		 * iterator failing, and also delete efficiently. Ordered by timeLastSent,
		 * NOT by timeout. Items we have not yet sent are at the beginning with 
		 * timeLastSent = -1. */
		internal DoublyLinkedListImpl<Items> nonEmptyItemsWithID;
		/** Items which have been sent within the last 10 minutes, so we need to track
		 * them for good round-robin, but which we don't have anything queued on right now. */
		internal DoublyLinkedListImpl<Items> emptyItemsWithID;
		IDictionary<long, Items> itemsByID;
		/** Non-urgent messages. Same order as in Items, so stuff to send first is at
		 * the beginning. */
		internal JavaLinkedList<MessageItem> itemsNonUrgent;
		// Construct structures lazily, we're protected by the overall synchronized.

		/** Add a new message. For a normal priority level, we just add it to the end of the list.
		 * It will be sent after the messages that are already queued, and its deadline is effectively
		 * the time it was submitted plus the timeout. For a priority level using round robin between
		 * peers, it is the same unless we have recently sent a message with the same UID. If we have,
		 * the timeout is relative to the last send. */
		public virtual void AddLast(MessageItem item) {
			// Clear the deadline for the item.
			item.ClearDeadline();
			if(logMINOR) CheckOrder();
			if(roundRobinBetweenUIDs) {
				long id = item.GetID();
				if(itemsByID != null) {
					Items it = itemsByID.JGet(id);
					if(it != null && it.timeLastSent > 0 && it.timeLastSent + timeout <= Java.CurrentTimeMillis()) {
						it.AddLast(item);
						if(it.GetParent() == emptyItemsWithID)
							MoveFromEmptyToNonEmptyBackward(it);
						else
							; // Assert(it.GetParent() == nonEmptyItemsWithID)
						if(logMINOR) CheckOrder();
						return;
					}
				}
			}
			AddToNonUrgent(item);
		}
		
		internal virtual void AddToNonUrgent(MessageItem item) {
			if(itemsNonUrgent == null)
				itemsNonUrgent = new JavaLinkedList<MessageItem>();
			ListIterator<MessageItem> it = itemsNonUrgent.ListIterator(itemsNonUrgent.Size());
			// MessageItem's can be created out of order, so the timestamps may not be consistent.
			// CONCURRENCY: This is not a problem in addNonUrgentMessages() because it is always called from one thread.
			while(true) {
				if(!it.HasPrevious()) {
					it.JAdd(item);
					if(logMINOR) CheckOrder();
					return;
				}
				MessageItem prev = it.Previous();
				if(item.submitted >= prev.submitted) {
					it.Next();
					it.JAdd(item);
					if(logMINOR) CheckOrder();
					return;
				}
			}
		}

		internal virtual void MoveToUrgent(long now) {
			if(logMINOR) CheckOrder();
			if(itemsNonUrgent == null) return;
			ListIterator<MessageItem> it = itemsNonUrgent.ListIterator();
			int moved = 0;
			while(it.HasNext()) {
				MessageItem item = it.Next();
				Items list = null;
				long id = item.GetID();
				if(itemsByID != null)
					list = itemsByID.JGet(id);
				bool moveIt = false;
				if(list != null && roundRobinBetweenUIDs) {
					if(list.timeLastSent + timeout <= now)
						moveIt = true;
				}
				if(item.submitted + timeout <= now) {
					moveIt = true;
				}
				if(moveIt) {
					if(logMINOR) Logger.Minor(this, "Moving message to urgent list: "+item);
					if(logMINOR) CheckOrder();
					// Move to urgent list
					if(itemsByID == null) {
						itemsByID = new JavaHashMap<long, Items>();
						if(nonEmptyItemsWithID == null)
							nonEmptyItemsWithID = new DoublyLinkedListImpl<Items>();
						list = new Items(id, item.submitted);
						AddToNonEmptyForward(list);
						itemsByID.JPut(id, list);
						if(logMINOR) CheckOrder();
					} else {
						if(list == null) {
							list = new Items(id, item.submitted);
							if(nonEmptyItemsWithID == null)
								nonEmptyItemsWithID = new DoublyLinkedListImpl<Items>();
							AddToNonEmptyForward(list);
							itemsByID.JPut(id, list);
							if(logMINOR) CheckOrder();
						} else {
							if(list.items.JIsEmpty()) {
								if(list.GetParent() == nonEmptyItemsWithID) {
									Logger.Error(this, "Was empty but was in nonEmptyItemsWithID: "+list);
								} else {
									; // Assert(list.GetParent() == emptyItemsWithID)
									// It already exists, so it has a valid time.
									// Which is probably in the past, so use Forward.
									// Must add it to the list before moving to non-empty because of assertion.
									MoveFromEmptyToNonEmptyForward(list);
								}
							} else {
								; // Assert(list.GetParent() == nonEmptyItemsWithID)
							}
							if(logMINOR) CheckOrder();
						}
					}
					list.AddLast(item);
					it.Remove();
					moved++;
					if(logMINOR) CheckOrder();
				} else if(!roundRobinBetweenUIDs)
					break;
			}
			if(logDEBUG && moved > 0)
				Logger.Debug(this, "Moved "+moved+" items to urgent round-robin");
			if(logMINOR) CheckOrder();
		}

		internal virtual void MoveFromEmptyToNonEmptyForward(Items list) {
			// Presumably is in emptyItemsWithID
			; // Assert(list.items.JIsEmpty())
			if(logMINOR) {
				if(list.GetParent() == nonEmptyItemsWithID) {
					Logger.Error(this, "Already in non-empty yet empty?!");
					return;
				}
			}
			if(emptyItemsWithID != null)
				emptyItemsWithID.JRemove(list);
			AddToNonEmptyForward(list);
		}
		
		internal virtual void AddToNonEmptyForward(Items list) {
			if(nonEmptyItemsWithID == null)
				nonEmptyItemsWithID = new DoublyLinkedListImpl<Items>();
			IEnumeration<Items> it = nonEmptyItemsWithID.Elements();
			while(it.HasMoreElements()) {
				Items compare = it.NextElement();
				if(compare.timeLastSent >= list.timeLastSent) {
					nonEmptyItemsWithID.InsertPrev(compare, list);
					return;
				}
			}
			nonEmptyItemsWithID.Push(list);
		}

		internal virtual void MoveFromEmptyToNonEmptyBackward(Items list) {
			// Presumably is in emptyItemsWithID
			emptyItemsWithID.JRemove(list);
			AddToNonEmptyBackward(list);
		}
		
		internal virtual void AddToNonEmptyBackward(Items list) {
			if(nonEmptyItemsWithID == null)
				nonEmptyItemsWithID = new DoublyLinkedListImpl<Items>();
			IEnumeration<Items> it = nonEmptyItemsWithID.ReverseElements();
			while(it.HasMoreElements()) {
				Items compare = it.NextElement();
				if(compare.timeLastSent <= list.timeLastSent) {
					nonEmptyItemsWithID.InsertNext(compare, list);
					return;
				}
			}
			nonEmptyItemsWithID.Unshift(list);
		}

		internal virtual void AddToEmptyBackward(Items list) {
			if(emptyItemsWithID == null)
				emptyItemsWithID = new DoublyLinkedListImpl<Items>();
			IEnumeration<Items> it = emptyItemsWithID.ReverseElements();
			while(it.HasMoreElements()) {
				Items compare = it.NextElement();
				if(compare.timeLastSent <= list.timeLastSent) {
					emptyItemsWithID.InsertNext(compare, list);
					return;
				}
			}
			emptyItemsWithID.Unshift(list);
		}

		/** Add a new message to the beginning i.e. send it as soon as possible (e.g. if
		 * we tried to send it and failed); it is assumed to already be urgent. */
		public virtual void AddFirst(MessageItem item) {
			// Keep the old deadline for the item.
			if(!roundRobinBetweenUIDs) {
				AddToNonUrgent(item);
				return;
			}
			if(logMINOR) CheckOrder();
			long id = item.GetID();
			Items list;
			if(itemsByID == null) {
				itemsByID = new JavaHashMap<long, Items>();
				if(nonEmptyItemsWithID == null)
					nonEmptyItemsWithID = new DoublyLinkedListImpl<Items>();
				list = new Items(id, -1);
				AddToNonEmptyForward(list);
				itemsByID.JPut(id, list);
			} else {
				list = itemsByID.JGet(id);
				if(list == null) {
					list = new Items(id, -1);
					if(nonEmptyItemsWithID == null)
						nonEmptyItemsWithID = new DoublyLinkedListImpl<Items>();
					nonEmptyItemsWithID.Unshift(list);
					itemsByID.JPut(id, list);
				} else {
					if(list.items.JIsEmpty()) {
						; // Assert(list.GetParent() == emptyItemsWithID)
						// It already exists, so it has a valid time.
						// Which is probably in the past, so use Forward.
						MoveFromEmptyToNonEmptyForward(list);
					} else
						; // Assert(list.GetParent() == nonEmptyItemsWithID)
				}
			}
			list.AddFirst(item);
			if(logMINOR) CheckOrder();
		}

		public virtual int Size() {
			int size = 0;
			if(nonEmptyItemsWithID != null)
				foreach (Items items in nonEmptyItemsWithID)
					size += items.items.Size();
			if(itemsNonUrgent != null)
				size += itemsNonUrgent.Size();
			return size;
		}

		public virtual int AddTo(MessageItem[] output, int ptr) {
			if(nonEmptyItemsWithID != null)
				foreach (Items list in nonEmptyItemsWithID)
					foreach (MessageItem item in list.items)
						output[ptr++] = item;
			if(itemsNonUrgent != null)
				foreach (MessageItem item in itemsNonUrgent)
					output[ptr++] = item;
			return ptr;
		}
		
		/** Check that nonEmptyItemsWithID is ordered correctly. 
		 * LOCKING: Caller must synchronize on PeerMessageQueue.this. */
		internal virtual void CheckOrder() {
			if(nonEmptyItemsWithID != null) {
				long prev = -1;
				Items prevItems = null;
				foreach (Items items in nonEmptyItemsWithID) {
					long thisTime = items.timeLastSent;
					if(thisTime < prev)
						Logger.Error(this, "Inconsistent order in non empty items with ID: prev timeout was "+prev+" for "+prevItems+" but this timeout is "+thisTime+" for "+items, new Exception("error"));
					prev = thisTime;
					prevItems = items;
				}
			}
			if(itemsNonUrgent != null) {
				long prev = -1;
				MessageItem prevItem = null;
				foreach (MessageItem item in itemsNonUrgent) {
					if(item.submitted < prev)
						Logger.Error(this, "Inconsistent order in itemsNonUrgent: prev submitted at "+prev+" but this at "+item.submitted+" prev is "+prevItem+" this is "+item);
					prev = item.submitted;
					prevItem = item;
				}
			}
		}

		/** Note that this does NOT consider the length of the queue, which can trigger a
		 * send. This is intentional, and is relied upon by the bulk-or-realtime logic in
		 * addMessages().
		 * @param t The initial urgent time. What we return must be less than or 
		 * equal to this. Convenient for chaining. 
		 * @param stopIfBeforeTime If the next urgent time is <= to this time, 
		 * return immediately.
		 */
		public virtual long GetNextUrgentTime(long t, long stopIfBeforeTime) {
			if(!roundRobinBetweenUIDs) {
				if(itemsNonUrgent != null && !itemsNonUrgent.JIsEmpty()) {
					t = Math.Min(t, itemsNonUrgent.GetFirst().submitted + timeout);
					if(t <= stopIfBeforeTime) return t;
				}
				; // Assert(nonEmptyItemsWithID == null)
				; // Assert(itemsByID == null)
			} else {
				if(nonEmptyItemsWithID != null) {
					foreach (Items items in nonEmptyItemsWithID) {
						if(items.items.JIsEmpty()) continue;
						if(items.timeLastSent > 0) {
							t = Math.Min(t, items.timeLastSent + timeout);
							if(t <= stopIfBeforeTime) return t;
						} else {
							// It is possible that something requeued isn't urgent, so check anyway.
							t = Math.Min(t, items.items.GetFirst().submitted + timeout);
							if(t <= stopIfBeforeTime) return t;
						}
					}
				}
				if(itemsNonUrgent != null && !itemsNonUrgent.JIsEmpty()) {
					foreach (MessageItem item in itemsNonUrgent) {
						long uid = item.GetID();
						Items items = itemsByID == null ? null : itemsByID.JGet(uid);
						if(items != null && items.timeLastSent > 0) {
							t = Math.Min(t, items.timeLastSent + timeout);
							if(t <= stopIfBeforeTime) return t;
						} else {
							t = Math.Min(t, item.submitted + timeout);
							if(t <= stopIfBeforeTime) return t;
							if(itemsByID == null) break; // Only the first one matters, since none have been sent.
						}
					}
				}
			}
			return t;
		}

		/**
		 * Add the size of messages in this queue to <code>length</code> until
		 * length is larger than <code>maxSize</code>, or all messages have
		 * been added.
		 * @param length the starting length
		 * @param maxSize the size at which to stop
		 * @return the resulting length after adding messages
		 */
		public virtual int AddSize(int length, int maxSize) {
			if(itemsNonUrgent != null) {
				foreach (MessageItem item in itemsNonUrgent) {
					int thisLen = item.GetLength();
					length += thisLen;
					if(length > maxSize) return length;
				}
			}
			if(nonEmptyItemsWithID != null) {
				foreach (Items list in nonEmptyItemsWithID) {
					foreach (MessageItem item in list.items) {
						int thisLen = item.GetLength();
						length += thisLen;
						if(length > maxSize) return length;
					}
				}
			}
			return length;
		}
		
		internal virtual MessageItem AddNonUrgentMessages(long now) {
			if(logMINOR) CheckOrder();
			if(itemsNonUrgent == null) return null;
			MessageItem ret;
			for(ListIterator<MessageItem> items = itemsNonUrgent.ListIterator();items.HasNext();) {
				MessageItem item = items.Next();
				items.Remove();
				item.SetDeadline(item.submitted + timeout);
				ret = item;
				if(itemsByID != null) {
					long id = item.GetID();
					Items tracker = itemsByID.JGet(id);
					if(tracker != null) {
						tracker.timeLastSent = now;
						IDoublyLinkedList<Items> parent = (IDoublyLinkedList<Items>)tracker.GetParent();
						// Demote the corresponding tracker to maintain round-robin.
						if(tracker.items.JIsEmpty()) {
							if(logDEBUG) Logger.Debug(this, "Moving "+tracker+" to end of empty list in addNonUrgentMessages");
							if(emptyItemsWithID == null)
								emptyItemsWithID = new DoublyLinkedListImpl<Items>();
							if(parent == null) {
								Logger.Error(this, "Tracker is in itemsByID but not in either list! (empty)");
							} else if(parent == emptyItemsWithID) {
								// Normal. Remove it so we can re-add it in the right place.
								emptyItemsWithID.JRemove(tracker);
							} else if(parent == nonEmptyItemsWithID) {
								Logger.Error(this, "Tracker is in non empty items list when is empty");
								nonEmptyItemsWithID.JRemove(tracker);
							} else
								; // Assert(false)
							AddToEmptyBackward(tracker);
						} else {
							if(logDEBUG) Logger.Debug(this, "Moving "+tracker+" to end of non-empty list in addNonUrgentMessages");
							if(nonEmptyItemsWithID == null)
								nonEmptyItemsWithID = new DoublyLinkedListImpl<Items>();
							if(parent == null) {
								Logger.Error(this, "Tracker is in itemsByID but not in either list! (non-empty)");
							} else if(parent == nonEmptyItemsWithID) {
								// Normal. Remove it so we can re-add it in the right place.
								nonEmptyItemsWithID.JRemove(tracker);
							} else if(parent == emptyItemsWithID) {
								Logger.Error(this, "Tracker is in empty items list when is non-empty");
								emptyItemsWithID.JRemove(tracker);
							} else
								; // Assert(false)
							AddToNonEmptyBackward(tracker);
						}
					}
				}
				if(logMINOR) CheckOrder();
				
				if(ret != null) return ret;
			}
			if(logMINOR) CheckOrder();
			return null;
		}

		/**
		 * Add messages to <code>messages</code> until there are no more
		 * messages to add.
		 *
		 * @param now the current time
		 * @param messages the list that messages will be added to
		 * @param maxMessages 
		 * @return the size of <code>messages</code>, multiplied by -1 if there were
		 * messages that didn't fit
		 */
		internal virtual MessageItem AddUrgentMessages(long now) {
			if(logMINOR) CheckOrder();
			MessageItem ret;
			while(true) {
				int lists = 0;
				if(nonEmptyItemsWithID == null) {
					if(logMINOR) Logger.Minor(this, "No non-empty items to send, not sending any urgent messages");
					return null;
				}
				lists += nonEmptyItemsWithID.Size();
				Items list = nonEmptyItemsWithID.Head();
				for(int i=0;i<lists && list != null;i++) {
					if(logMINOR) CheckOrder();
					if(list.items.JIsEmpty()) {
						// Should not happen, but check for it anyway since it keeps happening. :(
						Logger.Error(this, "List is in nonEmptyItemsWithID yet it is empty?!: "+list);
						nonEmptyItemsWithID.JRemove(list);
						AddToEmptyBackward(list);
						if(nonEmptyItemsWithID.JIsEmpty()) {
							if(logMINOR) Logger.Minor(this, "Run out of non-empty items to send");
							return null;
						}
						list = nonEmptyItemsWithID.Head();
						continue;
					}
					MessageItem item = list.items.GetFirst();
					list.items.RemoveFirst();
					// Move to end of list.
					Items prev = (Items)list.GetPrev();
					nonEmptyItemsWithID.JRemove(list);
					item.SetDeadline(list.timeLastSent + timeout);
					list.timeLastSent = now;
					if(!list.items.JIsEmpty()) {
						if(logDEBUG) Logger.Debug(this, "Moving "+list+" to end of non empty list in addUrgentMessages");
						AddToNonEmptyBackward(list);
					} else {
						if(logDEBUG) Logger.Debug(this, "Moving "+list+" to end of empty list in addUrgentMessages");
						AddToEmptyBackward(list);
					}
					if(prev == null)
						list = nonEmptyItemsWithID.Head();
					else
						list = (Items)prev.GetNext();
					ret = item;
					if(logMINOR) CheckOrder();
					if(ret != null) return ret;
				}
				if(logDEBUG)
					Logger.Debug(this, "No more messages queued at this priority");
				if(logMINOR) CheckOrder();
				return null;
			}
		}

		
		/**
		 * Add urgent messages, then non-urgent messages. Add a load message if need to.
		 * @param size
		 * @param now
		 * @param messages
		 * @param incomplete Will be set if there were more messages but they did not fit. If this is
		 * not set, we can try another priority.
		 * @return
		 */
		internal virtual MessageItem AddPriorityMessages(long now) {
			// Urgent messages first.
			if(logMINOR) {
				int nonEmpty = nonEmptyItemsWithID == null ? 0 : nonEmptyItemsWithID.Size();
				int empty = emptyItemsWithID == null ? 0 : emptyItemsWithID.Size();
				int byID = itemsByID == null ? 0 : itemsByID.Size();
				if(nonEmpty + empty < byID) {
					Logger.Error(this, "Leaking itemsByID? non empty = "+nonEmpty+" empty = "+empty+" by ID = "+byID+" on "+this);
				} else if(logDEBUG)
					Logger.Debug(this, "Items: non empty "+nonEmpty+" empty "+empty+" by ID "+byID+" on "+this);
			}
			if(roundRobinBetweenUIDs)
				MoveToUrgent(now);
			ClearOldNonUrgent(now);
			if(roundRobinBetweenUIDs) {
				MessageItem item = AddUrgentMessages(now);
				if(item != null) return item;
			} else {
				; // Assert(itemsByID == null)
			}
			// 	If no more urgent messages, try to add some non-urgent messages too.
			return AddNonUrgentMessages(now);
		}

		internal virtual void ClearOldNonUrgent(long now) {
			if(logMINOR) CheckOrder();
			int removed = 0;
			if(emptyItemsWithID == null) return;
			while(true) {
				if(logMINOR) CheckOrder();
				if(emptyItemsWithID.JIsEmpty()) return;
				Items list = emptyItemsWithID.Head();
				if(!list.items.JIsEmpty()) {
					// FIXME remove paranoia
					Logger.Error(this, "List with items in emptyItemsWithID!!");
					emptyItemsWithID.JRemove(list);
					AddToNonEmptyBackward(list);
					return;
				}
				if(list.timeLastSent == -1 || now - list.timeLastSent > FORGET_AFTER) {
					// FIXME: Urgh, what a braindead API! remove(Object) on a Map<Long, Items> !?!?!?!
					// Anyway we'd better check the return value!
					Items old = itemsByID.JRemove(list.id);
					if(old == null)
						Logger.Error(this, "List was not in the items by ID tracker: "+list.id);
					else if(old != list)
						Logger.Error(this, "Different list in the items by ID tracker: "+old+" not "+list+" for "+list.id);
					emptyItemsWithID.JRemove(list);
					removed++;
				} else {
					if(logDEBUG && removed > 0)
						Logger.Debug(this, "Removed "+removed+" old empty UID trackers");
					break;
				}
			}
		}

		public virtual void Clear() {
			emptyItemsWithID = null;
			nonEmptyItemsWithID = null;
			itemsByID = null;
			itemsNonUrgent = null;
			if(logMINOR) CheckOrder();
		}

		public virtual bool RemoveMessage(MessageItem item) {
			if(logMINOR) CheckOrder();
			long id = item.GetID();
			Items list;
			if(itemsByID != null) {
				list = itemsByID.JGet(id);
				if(list != null) {
					if(list.JRemove(item)) {
						if(list.items.JIsEmpty()) {
							nonEmptyItemsWithID.JRemove(list);
							AddToEmptyBackward(list);
						}
						if(logMINOR) CheckOrder();
						return true;
					}
				}
			}
			if(logMINOR) CheckOrder();
			if(itemsNonUrgent != null)
				return itemsNonUrgent.JRemove(item);
			else
				return false;
		}
		
		public virtual void RemoveUIDs(long[] list) {
			if(logMINOR) CheckOrder();
			if(itemsByID == null) return;
			foreach (long l in list) {
				Items items = itemsByID.JGet(l);
				if(items == null) continue;
				if(items.items.JIsEmpty()) {
					itemsByID.JRemove(l);
					; // Assert(emptyItemsWithID != null)
					; // Assert(items.GetParent() == emptyItemsWithID)
					emptyItemsWithID.JRemove(items);
				}
			}
			if(logMINOR) CheckOrder();
		}

		public virtual bool IsEmpty() {
			if(itemsNonUrgent != null && !itemsNonUrgent.JIsEmpty()) {
				return false;
			}
			if(nonEmptyItemsWithID != null) {
				foreach (Items items in nonEmptyItemsWithID) {
					if(items.items.JIsEmpty()) continue;
					return false;
				}
			}
			return true;
		}

		public bool JIsEmpty() => IsEmpty();
}

	private JavaRandom fastWeakRandom;
	internal PeerMessageQueue(JavaRandom fastWeakRandom) {
		this.fastWeakRandom = fastWeakRandom;
		queuesByPriority = new PrioQueue[DMT.NUM_PRIORITIES];
		for(int i=0;i<queuesByPriority.Length;i++) {
			if(i == DMT.PRIORITY_BULK_DATA)
				// Bulk: round-robin between UID's (timeout since last sent), long timeout.
				queuesByPriority[i] = new PrioQueue(PacketSender.MAX_COALESCING_DELAY_BULK, true);
			else if(i == DMT.PRIORITY_REALTIME_DATA)
				// Realtime: round-robin between UID's (timeout since last sent), short timeout.
				queuesByPriority[i] = new PrioQueue(PacketSender.MAX_COALESCING_DELAY, true);
			else
				// Everything else: Still round-robin between UID's, but timeout on submitted.
				queuesByPriority[i] = new PrioQueue(PacketSender.MAX_COALESCING_DELAY, false);
		}
	}

	/**
	 * Queue a <code>MessageItem</code> and return an estimate of the size of
	 * this queue. The value returned is the estimated number of bytes
	 * needed for sending the all messages in this queue. Note that if the
	 * returned estimate is higher than 1024, it might not cover all messages.
	 * @param item the <code>MessageItem</code> to queue
	 * @return an estimate of the size of this queue
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual int QueueAndEstimateSize(MessageItem item, int maxSize) {
		EnqueuePrioritizedMessageItem(item);
		int x = 0;
		foreach (PrioQueue pq in queuesByPriority) {
			if(pq.itemsNonUrgent != null) {
				foreach (MessageItem it in pq.itemsNonUrgent) {
					x += it.GetLength() + 2;
					if(x > maxSize)
						break;
				}
			}
			if(pq.nonEmptyItemsWithID != null) {
				foreach (PrioQueue.Items q in pq.nonEmptyItemsWithID)
					foreach (MessageItem it in q.items) {
						x += it.GetLength() + 2;
						if(x > maxSize)
							break;
					}
			}
		}
		return x;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long GetMessageQueueLengthBytes() {
		long x = 0;
		foreach (PrioQueue pq in queuesByPriority) {
			if(pq.nonEmptyItemsWithID != null)
				foreach (PrioQueue.Items q in pq.nonEmptyItemsWithID)
					foreach (MessageItem it in q.items)
						x += it.GetLength() + 2;
		}
		return x;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] private void EnqueuePrioritizedMessageItem(MessageItem addMe) {
		//Assume it goes on the end, both the common case
		short prio = addMe.GetPriority();
		queuesByPriority[prio].AddLast(addMe);
	}

	/**
	 * like enqueuePrioritizedMessageItem, but adds it to the front of those in the same priority.
	 * 
	 * WARNING: Pulling a message and then pushing it back will mess up the fairness 
	 * between UID's send order. Try to avoid it.
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual void PushfrontPrioritizedMessageItem(MessageItem addMe) {
		//Assume it goes on the front
		short prio = addMe.GetPriority();
		queuesByPriority[prio].AddFirst(addMe);
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual MessageItem[] GrabQueuedMessageItems() {
		int size = 0;
		foreach (PrioQueue queue in queuesByPriority)
			size += queue.Size();
		MessageItem[] output = new MessageItem[size];
		int ptr = 0;
		foreach (PrioQueue queue in queuesByPriority) {
			ptr = queue.AddTo(output, ptr);
			queue.Clear();
		}
		return output;
	}

	/**
	 * Get the time at which the next message must be sent. If any message is
	 * overdue, we will return a value less than now, which may not be completely
	 * accurate.
	 * @param t The current next urgent time. The return value will be no greater
	 * than this.
	 * @param returnIfBefore The current time. If the next urgent time is less than 
	 * this we return immediately rather than computing an accurate past value. 
	 * Set to Long.MAX_VALUE if you want an accurate value.
	 * @return The next urgent time, but can be too high if it is less than now.
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long GetNextUrgentTime(long t, long returnIfBefore) {
		foreach (PrioQueue queue in queuesByPriority) {
			t = Math.Min(t, queue.GetNextUrgentTime(t, returnIfBefore));
			if(t <= returnIfBefore) return t; // How much in the past doesn't matter, as long as it's in the past.
		}
		return t;
	}

	/**
	 * Returns <code>true</code> if there are messages that will timeout before
	 * <code>now</code>.
	 * @param now the timeout for messages waiting to be sent
	 * @return <code>true</code> if there are messages that will timeout before
	 * <code>now</code>
	 */
	public virtual bool MustSendNow(long now) {
		return GetNextUrgentTime(long.MaxValue, now) <= now;
	}

	/**
	 * Returns <code>true</code> if <code>minSize</code> + the length of all
	 * messages in this queue is greater than <code>maxSize</code>.
	 * @param minSize the starting size
	 * @param maxSize the maximum size
	 * @return <code>true</code> if <code>minSize</code> + the length of all
	 * messages in this queue is greater than <code>maxSize</code>
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool MustSendSize(int minSize, int maxSize) {
		int length = minSize;
		foreach (PrioQueue items in queuesByPriority) {
			length = items.AddSize(length, maxSize);
			if(length > maxSize) return true;
		}
		return false;
	}

	/** Grab a message to send. WARNING: PeerMessageQueue not only removes the message,
	 * it assumes it has been sent for purposes of fairness between UID's. You should try
	 * not to call this function if you are not going to be able to send the message: 
	 * check in advance if possible. */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual MessageItem GrabQueuedMessageItem(int minPriority) {
		long now = Java.CurrentTimeMillis();

		for(int i=0;i<DMT.PRIORITY_REALTIME_DATA;i++) {
			if(i < minPriority) continue;
			if(logMINOR) Logger.Minor(this, "Adding from priority "+i);
			MessageItem ret = queuesByPriority[i].AddPriorityMessages(now);
			if(ret != null) return ret;
		}
		
		

		// Include bulk or realtime, whichever is more urgent.
		bool tryRealtimeFirst;
		if(queuesByPriority[DMT.PRIORITY_REALTIME_DATA].JIsEmpty()) {
			tryRealtimeFirst = false;
		} else if(queuesByPriority[DMT.PRIORITY_BULK_DATA].JIsEmpty()) {
			tryRealtimeFirst = true;
		} else if(queuesByPriority[DMT.PRIORITY_BULK_DATA].GetNextUrgentTime(long.MaxValue, 0)
				>= queuesByPriority[DMT.PRIORITY_REALTIME_DATA].GetNextUrgentTime(long.MaxValue, 0)) {
			tryRealtimeFirst = true;
		} else {
			// 2% chance to use bulk in case of a draw to avoid starving the bulk queue.
			tryRealtimeFirst = this.fastWeakRandom.NextInt(50) > 0;
		}
		
		
		if(tryRealtimeFirst) {
			// Try realtime first
			if(logMINOR) Logger.Minor(this, "Trying realtime first");
			MessageItem ret = queuesByPriority[DMT.PRIORITY_REALTIME_DATA].AddPriorityMessages(now);
			if(ret != null) return ret;
			if(logMINOR) Logger.Minor(this, "Trying bulk");
			ret = queuesByPriority[DMT.PRIORITY_BULK_DATA].AddPriorityMessages(now);
			if(ret != null) return ret;
		} else {
			// Try bulk first
			if(logMINOR) Logger.Minor(this, "Trying bulk first");
			MessageItem ret = queuesByPriority[DMT.PRIORITY_BULK_DATA].AddPriorityMessages(now);
			if(ret != null) return ret;
			if(logMINOR) Logger.Minor(this, "Trying realtime");
			ret = queuesByPriority[DMT.PRIORITY_REALTIME_DATA].AddPriorityMessages(now);
			if(ret != null) return ret;
		}
		for(int i=DMT.PRIORITY_BULK_DATA+1;i<DMT.NUM_PRIORITIES;i++) {
			if(i < minPriority) continue;
			if(logMINOR) Logger.Minor(this, "Adding from priority "+i);
			MessageItem ret = queuesByPriority[i].AddPriorityMessages(now);
			if(ret != null) return ret;
		}
		// Nothing to send.
		return null;
	}
	
	public virtual bool RemoveMessage(MessageItem message) {
		lock (this) {
			short prio = message.GetPriority();
			if(!queuesByPriority[prio].RemoveMessage(message)) return false;
		}
		message.OnFailed();
		return true;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void RemoveUIDsFromMessageQueues(long[] list) {
		foreach (PrioQueue queue in queuesByPriority) {
			queue.RemoveUIDs(list);
		}
	}

	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}
}

