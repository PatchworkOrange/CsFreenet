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
 * Kept for migration only
 */
public class ManifestElement {
    /** Filename */
	private string name;
	
	/** Full name in the container it is inserted as part of. */
	private string fullName;
	
	/** Data to be inserted. Can be null, if the insert has completed. */
	private IBucket data;
	
	/** MIME type override. null => use default for filename */
	private string mimeOverride;
	
	/** Original size of the bucket. Can be set explicitly even if data == null. */
	private long dataSize;
	
	/** Redirect target */
	private FreenetURI targetURI;
	
    public virtual Freenet.Support.Api.ManifestElement Migrate(IBucketFactory bf, ClientContext context) {
        if(data == null) {
            if(targetURI == null) throw new ResumeFailedException("Must have either a URI or a redirect");
            return new Freenet.Support.Api.ManifestElement(name, fullName, mimeOverride, targetURI);
        } else {
            if(data.Size() != dataSize) throw new ResumeFailedException("Bucket in site insert changed size from "+dataSize+" to "+data.Size());
            data.OnResume(context);
            IRandomAccessBucket convertedData = BucketTools.ToRandomAccessBucket(data, bf);
            return new Freenet.Support.Api.ManifestElement(name, fullName, convertedData, mimeOverride, dataSize);
        }
	}
	
}
