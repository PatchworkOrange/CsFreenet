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

/**Writes a <code>Bucket</code> to an output stream.*/
public class SingleFileStreamGenerator : IStreamGenerator {

	private IBucket bucket;
	private bool persistent;

        private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(SingleFileStreamGenerator));


	internal SingleFileStreamGenerator(IBucket bucket, bool persistent) {
		this.bucket = bucket;
		this.persistent = persistent;
	}

	public virtual void WriteTo(Stream os, ClientContext context) {
		try{
			if(logMINOR) Logger.Minor(this, "Generating Stream", new Exception("debug"));
			Stream data = bucket.GetInputStream();
			try {
			FileUtil.Copy(data, os, -1);
			} finally {
			data.Close();
			}
			os.Close();
			bucket.Free();
			if(logMINOR) Logger.Minor(this, "Stream completely generated", new Exception("debug"));
		} finally {
			Closer.Close(bucket);
			Closer.Close(os);
		}
	}

	public virtual long Size() {
		return bucket.Size();
	}

}
