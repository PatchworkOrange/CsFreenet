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
 * Helper class to write FBlobs. Threadsafe, allows multiple getters to
 * write to the same BinaryBlobWriter.
 *
 * @author saces
 */
public class BinaryBlobWriter {
    
    private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(BinaryBlobWriter));

    
	private readonly HashSet<Key> _binaryBlobKeysAddedAlready;
	private readonly IBucketFactory _bf;
	private readonly List<IBucket> _buckets;
	private readonly IBucket _out;
	private readonly bool _isSingleBucket;

	private bool _started = false;
	private bool _finalized = false;

	private DataOutputStream _stream_cache = null;

	/**
	 * Persistent/'BigFile' constructor
	 * @param bf BucketFactory to generate internal buckets from
	 */
	public BinaryBlobWriter(IBucketFactory bf) {
		_binaryBlobKeysAddedAlready = new HashSet<Key>();
		_buckets = new List<IBucket>();
		_bf = bf;
		_out = null;
		_isSingleBucket = false;
	}

	/**
	 * Transient constructor
	 * @param out Bucket to write the result to
	 */
	public BinaryBlobWriter(IBucket @out) {
		_binaryBlobKeysAddedAlready = new HashSet<Key>();
		_buckets = null;
		_bf = null;
		// assert @out != null;
		_out = @out;
		_isSingleBucket = true;
	}

	private DataOutputStream GetOutputStream() {
		if (_finalized) {
			throw new BinaryBlobAlreadyClosedException("Already finalized (getting final data) on "+this);
		}
		if (_stream_cache==null) {
			if (_isSingleBucket) {
				_stream_cache = new DataOutputStream(_out.GetOutputStream());
			} else {
				IBucket newBucket = _bf.MakeBucket(-1);
				_buckets.JAdd(newBucket);
				_stream_cache = new DataOutputStream(newBucket.GetOutputStream());
			}
		}
		if (!_started) {
			BinaryBlob.WriteBinaryBlobHeader(_stream_cache);
			_started = true;
		}
		return _stream_cache;
	}

	/**
	 * Add a block to the binary blob.
	 * @throws IOException
	 * @throws BinaryBlobAlreadyClosedException 
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void AddKey(IClientKeyBlock block, ClientContext context) {
		Key key = block.GetKey();
		if(_binaryBlobKeysAddedAlready.JContains(key)) return;
		BinaryBlob.WriteKey(GetOutputStream(), block.GetBlock(), key);
		_binaryBlobKeysAddedAlready.JAdd(key);
	}

	/**
	 * finalize the return bucket
	 * @throws IOException
	 * @throws BinaryBlobAlreadyClosedException 
	 */
	public virtual void FinalizeBucket() {
		if (_finalized) {
			throw new BinaryBlobAlreadyClosedException("Already finalized (closing blob).");
		}
		FinalizeBucket(true);
	}

	private void FinalizeBucket(bool mark) {
		if (_finalized) throw new BinaryBlobAlreadyClosedException("Already finalized (closing blob - 2).");
		if(logMINOR) Logger.Minor(this, "Finalizing binary blob "+this, new Exception("debug"));
		if (!_isSingleBucket) {
			if (!mark && (_buckets.Size()==1)) {
				return;
			}
			IBucket @out = _bf.MakeBucket(-1);
			GetSnapshot(@out, mark);
			for (int i=0,n=_buckets.Size(); i<n;i++) {
				_buckets.JGet(i).Free();
			}
			if (mark) {
				@out.SetReadOnly();
			}
			_buckets.Clear();
			_buckets.JAdd(0, @out);
		} else if (mark){
			DataOutputStream @out = new DataOutputStream(GetOutputStream());
			try {
			BinaryBlob.WriteEndBlob(@out);
			} finally {
			@out.Close();
			}
		}
		if (mark) {
			_finalized = true;
		}
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void GetSnapshot(IBucket bucket) {
		if (_buckets.JIsEmpty()) return;
		if (_finalized) {
			BucketTools.Copy(_buckets.JGet(0), bucket);
			return;
		}
		GetSnapshot(bucket, true);
	}

	private void GetSnapshot(IBucket bucket, bool addEndmarker) {
		if (_buckets.JIsEmpty()) return;
		if (_finalized) {
			throw new BinaryBlobAlreadyClosedException("Already closed (getting final data snapshot)");
		}
		Stream @out = bucket.GetOutputStream();
		try {
		for (int i=0,n=_buckets.Size(); i<n;i++) {
			BucketTools.CopyTo(_buckets.JGet(i), @out, -1);
		}
		if (addEndmarker) {
			DataOutputStream dout = new DataOutputStream(@out);
			BinaryBlob.WriteEndBlob(dout);
			dout.Flush();
		}
		} finally {
			@out.Close();
		}
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual IBucket GetFinalBucket() {
		if (!_finalized) {
			throw new InvalidOperationException("Not finalized!");
		}
		if (_isSingleBucket) {
			return _out;
		} else {
			return _buckets.JGet(0);
		}
	}

	public class BinaryBlobAlreadyClosedException : Exception {
		public BinaryBlobAlreadyClosedException(string message) : base(message) {
		}
		
	}

	public virtual bool IsFinalized() {
		return _finalized;
	}
}
