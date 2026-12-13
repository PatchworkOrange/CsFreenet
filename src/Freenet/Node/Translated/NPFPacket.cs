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
public partial class NPFPacket {
	private static bool logDEBUG => Logger.ShouldLog(LogLevel.DEBUG, typeof(NPFPacket));
	private static readonly bool __staticInit1 = StaticInit1();
	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;
	}

	private int sequenceNumber;
	private readonly SortedSet<int> acks = new JavaTreeSet<int>();
	private readonly IList<MessageFragment> fragments = new List<MessageFragment>();
	/** Messages that are specific to a single packet and can be happily lost if it is lost. 
	 * They must be processed before the rest of the messages.
	 * With early versions, these might be bogus, so be careful parsing them. */
	private readonly IList<byte[]> lossyMessages = new JavaLinkedList<byte[]>();
	private bool error;
	private int length = 5; //Sequence number (4), numAcks(1)
	private int ackRangeCount = 0;
	private int ackBlockByteSize = 0;
	
	public static NPFPacket Create(byte[] plaintext, IBasePeerNode pn) {
		NPFPacket packet = new NPFPacket();
		if (pn == null) throw new ArgumentException("Can't estimate an ack type of received packet");
		int offset = 0;

		if(plaintext.Length < (offset + 5)) { //Sequence number + the number of acks
			packet.error = true;
			return packet;
		}

		packet.sequenceNumber = ((plaintext[offset] & 0xFF) << 24)
		                | ((plaintext[offset + 1] & 0xFF) << 16)
		                | ((plaintext[offset + 2] & 0xFF) << 8)
		                | (plaintext[offset + 3] & 0xFF);
		offset += 4;

		//Process received acks

			int numAckRanges = plaintext[offset++] & 0xFF;
			if (numAckRanges > 0) {
				try {
					int ack, prevAck = 0;
					
					for(int i = 0; i < numAckRanges; i++) {
						if (i == 0) {
							ack = ((plaintext[offset] & 0xFF) << 24)
						               | ((plaintext[offset + 1] & 0xFF) << 16)
						               | ((plaintext[offset + 2] & 0xFF) << 8)
						               | (plaintext[offset + 3] & 0xFF);
							offset += 4;
						} else {
							int distanceFromPrevious = (plaintext[offset++] & 0xFF);
							if (distanceFromPrevious != 0) {
								ack = prevAck + distanceFromPrevious;
							} else {
								// Far offset
								ack = ((plaintext[offset] & 0xFF) << 24)
							               | ((plaintext[offset + 1] & 0xFF) << 16)
							               | ((plaintext[offset + 2] & 0xFF) << 8)
							               | (plaintext[offset + 3] & 0xFF);
								offset += 4;
							}
						}
						
						int rangeSize = (plaintext[offset++] & 0xFF);
						for (int j = 1; j <= rangeSize; j++) {
							packet.acks.JAdd(ack++);
						}
						
						prevAck = ack-1;
					}
				} catch (IndexOutOfRangeException e) {
					// The packet's length is not big enough
					packet.error = true;
					return packet;
				}
			}

		//Handle received message fragments
		int prevFragmentID = -1;
		while(offset < plaintext.Length) {
			bool shortMessage = (plaintext[offset] & 0x80) != 0;
			bool isFragmented = (plaintext[offset] & 0x40) != 0;
			bool firstFragment = (plaintext[offset] & 0x20) != 0;

			if(!isFragmented && !firstFragment) {
				// Padding or lossy messages.
				offset = TryParseLossyMessages(packet, plaintext, offset);
				break;
			}

			int messageID = -1;
			if((plaintext[offset] & 0x10) != 0) {
				if(plaintext.Length < (offset + 4)) {
					packet.error = true;
					return packet;
				}

				messageID = ((plaintext[offset] & 0x0F) << 24)
				                | ((plaintext[offset + 1] & 0xFF) << 16)
				                | ((plaintext[offset + 2] & 0xFF) << 8)
				                | (plaintext[offset + 3] & 0xFF);
				offset += 4;
			} else {
				if(plaintext.Length < (offset + 2)) {
					packet.error = true;
					return packet;
				}

				if(prevFragmentID == -1) {
					Logger.Warning(typeof(NPFPacket), "First fragment doesn't have full message id");
					packet.error = true;
					return packet;
				}
				messageID = prevFragmentID + (((plaintext[offset] & 0x0F) << 8)
				                | (plaintext[offset + 1] & 0xFF));
				offset += 2;
			}
			prevFragmentID = messageID;

			int requiredLength = offset
			                + (shortMessage ? 1 : 2)
			                + (isFragmented ? (shortMessage ? 1 : 3) : 0);
			if(plaintext.Length < requiredLength) {
				packet.error = true;
				return packet;
			}

			int fragmentLength;
			if(shortMessage) {
				fragmentLength = plaintext[offset++] & 0xFF;
			} else {
				fragmentLength = ((plaintext[offset] & 0xFF) << 8)
				                | (plaintext[offset + 1] & 0xFF);
				offset += 2;
			}

			int messageLength = -1;
			int fragmentOffset = 0;
			if(isFragmented) {
				int value;
				if(shortMessage) {
					value = plaintext[offset++] & 0xFF;
				} else {
					value = ((plaintext[offset] & 0xFF) << 8)
							| (plaintext[offset + 1] & 0xFF);
					offset += 2;
				}

				if(firstFragment) {
					messageLength = value;
					if(messageLength == fragmentLength) {
						Logger.Warning(typeof(NPFPacket), "Received fragmented message, but fragment contains the entire message");
					}
				} else {
					fragmentOffset = value;
				}
			} else {
				messageLength = fragmentLength;
			}
			if((offset + fragmentLength) > plaintext.Length) {
				Logger.Error(typeof(NPFPacket), "Fragment doesn't fit in the received packet: offset is "+offset+" fragment length is "+fragmentLength+" plaintext length is "+plaintext.Length+" message length "+messageLength+" message ID "+messageID+(pn == null ? "" : (" from "+pn.ShortToString())));
				packet.error = true;
				break;
			}
			byte[] fragmentData = JavaArrays.CopyOfRange(plaintext, offset, offset + fragmentLength);
			offset += fragmentLength;

			packet.fragments.JAdd(new MessageFragment(shortMessage, isFragmented, firstFragment,
			                messageID, fragmentLength, messageLength, fragmentOffset, fragmentData, null));
		}
		
		packet.length = offset;

		return packet;
	}

	private static int TryParseLossyMessages(NPFPacket packet,
			byte[] plaintext, int offset) {
		int origOffset = offset;
		while(true) {
			if(plaintext[offset] != 0x1F)
				return offset; // Padding
			// Else it might be some per-packet lossy messages
			offset++;
			if(offset >= plaintext.Length) {
				packet.lossyMessages.Clear();
				return origOffset;
			}
			int len = plaintext[offset] & 0xFF;
			offset++;
			if(len > plaintext.Length - offset) {
				packet.lossyMessages.Clear();
				return origOffset;
			}
			byte[] fragment = JavaArrays.CopyOfRange(plaintext, offset, offset + len);
			packet.lossyMessages.JAdd(fragment);
			offset += len;
			if(offset == plaintext.Length) return offset;
		}
	}

	public virtual int ToBytes(byte[] buf, int offset, JavaRandom paddingGen) {
	    int origOffset = offset;
		buf[offset] = (byte) (sequenceNumber >>> 24);
		buf[offset + 1] = (byte) (sequenceNumber >>> 16);
		buf[offset + 2] = (byte) (sequenceNumber >>> 8);
		buf[offset + 3] = (byte) (sequenceNumber);
		offset += 4;

		//Add acks

			buf[offset++] = (byte) (ackRangeCount);
			IRemovableIterator<int> acksIterator = acks.Iterator();
			if(acksIterator.HasNext()) {
				int startRange = 0, endRange = -1;
				int nextAck = acksIterator.Next();
				for (int i = 0; acksIterator.HasNext(); i++) {
				    ; // Assert(nextAck - endRange >= 0)
					if (i == 0 || (nextAck - endRange >= 254)) {
					    if(i != 0)
					        buf[offset++] = (byte) 0; // Mark a far offset
						buf[offset] = (byte) (nextAck >>> 24);
						buf[offset + 1] = (byte) (nextAck >>> 16);
						buf[offset + 2] = (byte) (nextAck >>> 8);
						buf[offset + 3] = (byte) (nextAck);
						offset += 4;
					} else {
						; // Assert(nextAck - endRange < 254)
						buf[offset++] = (byte) (nextAck - endRange);
					}
					
					endRange = startRange = nextAck;
					
					while(acksIterator.HasNext() &&  ((nextAck = acksIterator.Next()) - endRange == 1) &&  (endRange - startRange < 254)) {
						endRange++;
					}
					
					byte rangeSize = (byte) (endRange - startRange + 1);
					buf[offset++] = rangeSize;
					
					// TODO: Add zero-cost dub-acks if any
				}
				if (nextAck != endRange) { // Edge-case when the last ack does not fit into previous range
                    ; // Assert(nextAck - endRange >= 0)
					if (nextAck - endRange >= 254 && endRange != -1) {
						buf[offset++] = (byte) 0; // Mark a far offset
					}
					if (ackRangeCount == 1 || (nextAck - endRange >= 254)) {
						buf[offset] = (byte) (nextAck >>> 24);
						buf[offset + 1] = (byte) (nextAck >>> 16);
						buf[offset + 2] = (byte) (nextAck >>> 8);
						buf[offset + 3] = (byte) (nextAck);
						offset += 4;
						buf[offset++] = (byte) 1;
					} else {
						buf[offset++] = (byte) (nextAck - endRange);
						buf[offset++] = (byte) 1;
					}
				}
			}
		
		//Add fragments
		int prevFragmentID = -1;
		foreach (MessageFragment fragment in fragments) {
			if(fragment.shortMessage) buf[offset] = (byte) ((buf[offset] & 0xFF) | 0x80);
			if(fragment.isFragmented) buf[offset] = (byte) ((buf[offset] & 0xFF) | 0x40);
			if(fragment.firstFragment) buf[offset] = (byte) ((buf[offset] & 0xFF) | 0x20);

			if(prevFragmentID == -1 || (fragment.messageID - prevFragmentID >= 4096)) {
				buf[offset] = (byte) ((buf[offset] & 0xFF) | 0x10);
				buf[offset] = (byte) ((buf[offset] & 0xFF) | ((fragment.messageID >>> 24) & 0x0F));
				buf[offset + 1] = (byte) (fragment.messageID >>> 16);
				buf[offset + 2] = (byte) (fragment.messageID >>> 8);
				buf[offset + 3] = (byte) (fragment.messageID);
				offset += 4;
			} else {
				int compressedMsgID = fragment.messageID - prevFragmentID;
				buf[offset] = (byte) ((buf[offset] & 0xFF) | ((compressedMsgID >>> 8) & 0x0F));
				buf[offset + 1] = (byte) (compressedMsgID);
				offset += 2;
			}
			prevFragmentID = fragment.messageID;

			if(fragment.shortMessage) {
				buf[offset++] = (byte) (fragment.fragmentLength);
			} else {
				buf[offset] = (byte) (fragment.fragmentLength >>> 8);
				buf[offset + 1] = (byte) (fragment.fragmentLength);
				offset += 2;
			}

			if(fragment.isFragmented) {
				// If firstFragment is true, add total message length. Else, add fragment offset
				int value = fragment.firstFragment ? fragment.messageLength : fragment.fragmentOffset;

				if(fragment.shortMessage) {
					buf[offset++] = (byte) (value);
				} else {
					buf[offset] = (byte) (value >>> 8);
					buf[offset + 1] = (byte) (value);
					offset += 2;
				}
			}

			Array.Copy(fragment.fragmentData, 0, buf, offset, fragment.fragmentLength);
			offset += fragment.fragmentLength;
		}
		
		if(!lossyMessages.JIsEmpty()) {
			foreach (byte[] msg in lossyMessages) {
				buf[offset++] = 0x1F;
				; // Assert(msg.Length <= 255)
				buf[offset++] = (byte) msg.Length;
				Array.Copy(msg, 0, buf, offset, msg.Length);
				offset += msg.Length;
			}
		}

        ; // Assert(offset - origOffset == length)

		if(offset < buf.Length) {
			//More room, so add padding
			Util.RandomBytes(paddingGen, buf, offset, buf.Length - offset);

			byte b = (byte) (buf[offset] & 0x9F); //Make sure firstFragment and isFragmented isn't set
			if(b == 0x1F)
				b = (byte)0x9F; // Make sure it doesn't match the pattern for lossy messages
			buf[offset] = b;
		}
		
		return offset;
	}

	public virtual bool AddAck(int ack, int maxPacketSize) {
		if(ack < 0) throw new ArgumentException("Got negative ack: " + ack);
		if(acks.JContains(ack)) return true;
		
			acks.JAdd(ack);
			int nearRangeCount = 0, farRangeCount = 0;
	
			IRemovableIterator<int> acksIterator = acks.Iterator();
			int startRange = 0, endRange = -1;
			int nextAck = acksIterator.Next();
			while (acksIterator.HasNext()) {
				if (nextAck - endRange > 254 && endRange != -1) {
					farRangeCount++;
				} else {
					nearRangeCount++;
				}
				endRange = startRange = nextAck;
				while(acksIterator.HasNext() && ((nextAck = acksIterator.Next()) - endRange == 1) && (endRange - startRange < 254)) {
					endRange++;
				}
				// TODO: Add zero-cost dub-acks if any
			}
			if (nextAck != endRange) {
				if (nextAck - endRange < 254 || endRange == -1) {
					nearRangeCount++;
				} else {
					farRangeCount++;
				}
			}
			if (nearRangeCount + farRangeCount > 254) {
				acks.JRemove(ack);
				return false;
			}
			//              (start + offset) + (rangeCount-1)    *(1byte deltaFromPrevios + length) + farRangeCount*(flag + 4byte packetSequenceNumber + length)
			int blockSize = 5                + (nearRangeCount-1)*2                                 + farRangeCount*6;
			int finalLength = length + blockSize - ackBlockByteSize;
			if(finalLength > maxPacketSize) {
			    acks.JRemove(ack);
			    return false;
			}
			length = finalLength;
			ackBlockByteSize = blockSize;
			ackRangeCount = farRangeCount + nearRangeCount;

		return true;
	}

	private int oldMsgIDLength;
	public virtual int AddMessageFragment(MessageFragment frag) {
		length += frag.Length();
		fragments.JAdd(frag);
		JavaArrays.SortList(fragments, new MessageFragmentComparator());

		int msgIDLength = 0;
		int prevMessageID = -1;
		foreach (MessageFragment fragment in fragments) {
			if((prevMessageID == -1) || (fragment.messageID - prevMessageID >= 4096)) {
				msgIDLength += 2;
			}
			prevMessageID = fragment.messageID;
		}

		length += (msgIDLength - oldMsgIDLength);
		oldMsgIDLength = msgIDLength;

		return length;
	}
	
	public virtual int AddLossyMessage(byte[] buf) {
		if(buf.Length > 255) throw new ArgumentException();
		lossyMessages.JAdd(buf);
		length += buf.Length + 2;
		return length;
	}
	
	public virtual bool AddLossyMessage(byte[] buf, int maxPacketSize) {
		if(length + buf.Length + 2 > maxPacketSize) return false;
		if(buf.Length > 255) throw new ArgumentException();
		lossyMessages.JAdd(buf);
		length += buf.Length + 2;
		return true;
	}
	
	public virtual void RemoveLossyMessage(byte[] buf) {
		if(lossyMessages.JRemove(buf)) {
			length -= buf.Length + 2;
		}
	}
	/** Get the list of lossy messages. Note that for early versions these may be bogus,
	 * so be careful when parsing them. Note also that these must be processed before the
	 * rest of the messages on the packet. */
	public virtual IList<byte[]> GetLossyMessages() {
		return lossyMessages;
	}

	public virtual bool GetError() {
		return error;
        }

	public virtual IList<MessageFragment> GetFragments() {
		return fragments;
        }

	public virtual int GetSequenceNumber() {
		return sequenceNumber;
        }

	public virtual void SetSequenceNumber(int sequenceNumber) {
		this.sequenceNumber = sequenceNumber;
	}

	public virtual SortedSet<int> GetAcks() {
		return acks;
        }

	public virtual int GetLength() {
		return length;
	}

	public override string ToString() {
		return "Packet " + sequenceNumber + ": " + length + " bytes, " + acks.Size() + " acks, " + fragments.Size() + " fragments";
	}

	public partial class MessageFragmentComparator : IComparer<MessageFragment> {
		public virtual int Compare(MessageFragment frag1, MessageFragment frag2) {
			if(frag1.messageID < frag2.messageID) return -1;
			if(frag1.messageID == frag2.messageID) return 0;
			return 1;
		}
	}

	public virtual void OnSent(int totalPacketLength, IBasePeerNode pn) {
		int totalMessageData = 0;
		int size = fragments.Size();
		int biggest = 0;
		foreach (MessageFragment frag in fragments) {
			totalMessageData += frag.fragmentLength;
			size++;
			if(biggest < frag.messageLength) biggest = frag.messageLength;
		}
		int overhead = totalPacketLength - totalMessageData;
		if(logDEBUG) Logger.Debug(this, "Total packet overhead: "+overhead+" for "+size+" messages total message length "+totalMessageData+" total packet length "+totalPacketLength+" biggest message "+biggest);
		foreach (MessageFragment frag in fragments) {
			// frag.wrapper is always non-null on sending.
			frag.wrapper.OnSent(frag.fragmentOffset, frag.fragmentOffset + frag.fragmentLength - 1, overhead / size, pn);
		}			
	}
	
	internal virtual string FragmentsAsString() {
		return JavaArrays.ToString(fragments.ToArray());
	}

	public virtual int CountAcks() {
		return acks.Size();
	}

	/**
	 * @return True if there are no MessageFragment's to send.
	 */
	public virtual bool NoFragments() {
		return fragments.JIsEmpty();
	}

	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}
}
