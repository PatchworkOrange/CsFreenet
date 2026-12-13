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

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
public partial class MessageWrapper {
	private readonly MessageItem item;
	private readonly bool isShortMessage;
	private readonly int messageID;
	private bool reportedSent;
	private readonly long created;
	private int resends;

	//Sorted lists of non-overlapping ranges. If you need to lock both, lock sent first
	private readonly SparseBitmap acks = new SparseBitmap();
	private readonly SparseBitmap sent = new SparseBitmap();
	private readonly SparseBitmap everSent = new SparseBitmap();
	
	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(MessageWrapper));
	private static bool logDEBUG => Logger.ShouldLog(LogLevel.DEBUG, typeof(MessageWrapper));
	private static readonly bool __staticInit1 = StaticInit1();
	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;
	}

	public MessageWrapper(MessageItem item, int messageID) { this.alreadyAcked = false;
		this.item = item;
		isShortMessage = item.buf.Length <= 255;
		this.messageID = messageID;
		created = Java.CurrentTimeMillis();
	}

	private bool alreadyAcked;
	public virtual bool Ack(int start, int end) {
		return Ack(start, end, null);
	}
	
	/**
	 * Mark the given range as received.
	 *
	 * @param start the first byte to be marked
	 * @param end the last byte to be marked
	 * @param pn just for logging
	 * @return True if the whole packet has now been acked. False otherwise.
	 */
	public virtual bool Ack(int start, int end, IBasePeerNode pn) {
		lock (acks) {
			acks.JAdd(start, end);
			if(acks.JContains(0, item.buf.Length - 1)) {
				if(!alreadyAcked) {
					if(item.cb != null) {
						foreach (IAsyncMessageCallback cb in item.cb) {
							cb.Acknowledged();
						}
					}
					alreadyAcked = true;
					if(logMINOR)
						Logger.Minor(this, "Total round trip time for message "+messageID+" : "+item+" : "+(Java.CurrentTimeMillis() - created)+" in "+resends+" resends"+(pn == null ? "" : " for "+pn.ShortToString()));
				}
				return true;
			}
		}
		return false;
	}

	/**
	 * Marks the given range of bytes as lost and returns the number of bytes
	 * that were lost. The input range is inclusive.
	 * @param start The first byte that is lost
	 * @param end The last byte that is lost
	 * @return The number of bytes lost
	 */
	public virtual int Lost(int start, int end) {
		if(logDEBUG) Logger.Debug(this, "Lost from "+start+" to "+end+" on "+this.messageID);
		int size = end - start + 1;
		lock (sent) {
		lock (acks) {
			resends++;
			sent.Remove(start, end);

			foreach (int[] range in acks) {
				if(range[1] < start) continue;
				if(range[0] > end) continue;

				int toAddStart = Math.Max(start, range[0]);
				int toAddEnd = Math.Min(end, range[1]);
				if(toAddStart == toAddEnd || toAddStart > toAddEnd) continue;
				Logger.Warning(this, "Lost range (" + start + "->" + end + ") is overlapped by acked range ("
						+ range[0] + "->" + range[1] + "). Adding " + toAddStart + "->"
						+ toAddEnd + " to sent");
				sent.JAdd(toAddStart, toAddEnd);
				size -= (toAddEnd - toAddStart + 1);
			}
		}
		}

		return size;
	}

	public virtual int GetMessageID() {
		return messageID;
	}

	public virtual int GetLength() {
		return item.buf.Length;
	}

	public virtual bool IsFragmented(int length) {
		if(length < item.buf.Length) {
			//Can't send everything, so we have to fragment
			return true;
		}

		lock (sent) {
			lock (acks) {
				if(sent.JIsEmpty() && acks.JIsEmpty()) {
					//We haven't sent anything yet, so we can send it in one fragment
					return false;
				}
			}

			if(sent.JContains(0, item.buf.Length - 1)) {
				//It can be sent in one go, and we have already sent everything
				return false;
			}
		}
		return true;
	}

	public virtual int GetPriority() {
		return item.GetPriority();
	}

	public virtual bool IsFirstFragment() {
		lock (sent) {
		lock (acks) {
			return sent.JIsEmpty() && acks.JIsEmpty();
		}
		}
	}

	/**
	 * Returns a {@code MessageFragment} with a length of {@code maxLength} or
	 * less, or {@code null} if there is nothing to send. Ranges that have been
	 * returned by this function, and not marked as lost, and data that has been
	 * acked is never returned.
	 * @param maxLength The maximum length of the returned fragment
	 * @return a {@code MessageFragment} with a length of {@code maxLength} or less
	 */
	public virtual MessageFragment GetMessageFragment(int maxLength) {
		int start = 0;
		int end = item.buf.Length - 1;

		int dataLength;
		byte[] fragmentData;
		lock (sent) {
			foreach (int[] range in sent) {
				if(range[0] == start) {
					start = range[1] + 1;
				} else if (range[0] - start > 0) {
					end = range[0] - 1;
				}
			}

			if(start >= item.buf.Length) {
				return null;
			}

			dataLength = maxLength
			- 2 //Message id + flags
			- (isShortMessage ? 1 : 2); //Fragment length

			if(IsFragmented(dataLength)) {
				dataLength -= (isShortMessage ? 1 : 3); //Message length / fragment offset
			}

			dataLength = Math.Min(end - start + 1, dataLength);
			if(dataLength <= 0) return null;

			fragmentData = JavaArrays.CopyOfRange(item.buf, start, start+dataLength);

			sent.JAdd(start, start + dataLength - 1);
			if(logDEBUG) Logger.Debug(this, "Using range "+start+" to "+(start+dataLength-1)+" gives "+sent+" on "+messageID);
		}

		bool isFragmented = !((start == 0) && (dataLength == item.buf.Length));
		return new MessageFragment(isShortMessage, isFragmented, start == 0, messageID, dataLength,
		                item.buf.Length, start, fragmentData, this);
	}

	public virtual void OnDisconnect() {
		item.OnDisconnect();
	}
	
	internal virtual MessageItem GetItem() {
		return item;
	}

	/**
	 * Returns {@code true} if all the data of this {@code MessageWrapper} has been sent, and {@code false} otherwise.
	 * @return {@code true} if all the data of this {@code MessageWrapper} has been sent
	 */
	public virtual bool AllSent() {
		lock (sent) {
			return sent.JContains(0, item.buf.Length-1);
		}
	}

	/**
	 * Called when data from this {@code MessageWrapper} is sent to another node.
	 * @param start The first byte that is sent
	 * @param end The last byte that is sent
	 * @param overhead The number of extra bytes used to send this message
	 */
	public virtual void OnSent(int start, int end, int overhead, IBasePeerNode pn) {
		int report = 0;
		int resent = 0;
		bool completed = false;
		lock (sent) {
			if(everSent.JContains(start, end)) {
				report = 0;
				resent = end - start + 1 + overhead;
			} else {
				report = everSent.NotOverlapping(start, end);
				resent = end - start + 1 - report;
				if(report > 0 && resent == 0)
					report += overhead;
				else if(resent > 0 && report == 0)
					resent += overhead;
				else {
					report += (overhead / 2);
					resent += (overhead - (overhead / 2));
				}
			}
			everSent.JAdd(start, end);
			if(everSent.JContains(0, item.buf.Length-1)) {
				// Maybe completed
				if(reportedSent)
					completed = false;
				else {
					completed = true;
					reportedSent = true;
				}
			}
		}
		if(report != 0)
			item.OnSent(report);
		if(resent != 0 && pn != null)
			pn.ResentBytes(resent);
		if(completed)
			item.OnSentAll();
	}

	internal virtual SparseBitmap GetSent() {
		return new SparseBitmap(sent);
	}

	internal virtual SparseBitmap GetAcks() {
		return new SparseBitmap(acks);
	}

	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}
}
